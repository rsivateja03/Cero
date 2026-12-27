using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;

namespace Cero.App.Windows;

/// <summary>Shader management, audio device refresh, and subtitle font/color controls for SettingsWindow.</summary>
public sealed partial class SettingsWindow
{
    private async void AddShader_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            picker.FileTypeFilter.Add(".glsl");
            picker.FileTypeFilter.Add(".hook");

            IReadOnlyList<PickFileResult> files = await picker.PickMultipleFilesAsync();
            if (files.Count == 0 || _isClosed)
                return;

            Directory.CreateDirectory(AppPaths.ShadersDirectory);
            var copiedPaths = new List<string>(files.Count);
            foreach (PickFileResult file in files)
            {
                if (string.IsNullOrWhiteSpace(file.Path) || !File.Exists(file.Path))
                    continue;

                string safeName = Path.GetFileName(file.Path);
                if (string.IsNullOrWhiteSpace(safeName))
                    continue;

                string destPath = Path.Combine(AppPaths.ShadersDirectory, safeName);
                if (!string.Equals(Path.GetFullPath(file.Path), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                    File.Copy(file.Path, destPath, overwrite: true);

                copiedPaths.Add(destPath);
            }

            if (copiedPaths.Count == 0)
                return;

            Preferences updated = _store.Update(p =>
            {
                var list = new List<string>(p.ShaderPaths);
                foreach (string path in copiedPaths)
                    list.Add(path);

                return p with { ShaderPaths = list };
            });

            BuildShaderList(updated);
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Import shader failed", ex);
        }
    }

    private void ClearShaders_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> existing = _store.Current.ShaderPaths;
        Preferences updated = _store.Update(p => p with { ShaderPaths = [], DefaultShaderPaths = [] });
        foreach (string path in existing)
            TryDeleteManagedShaderFile(path);

        BuildShaderList(updated);
    }

    private void RemoveSelectedShader_Click(object sender, RoutedEventArgs e)
    {
        if (ShaderFilesCombo.SelectedItem is not ComboBoxItem { Tag: string targetPath })
            return;

        Preferences updated = _store.Update(cur => cur with
        {
            ShaderPaths = cur.ShaderPaths.Where(s => !string.Equals(s, targetPath, StringComparison.OrdinalIgnoreCase)).ToArray(),
            DefaultShaderPaths = cur.DefaultShaderPaths.Where(s => !string.Equals(s, targetPath, StringComparison.OrdinalIgnoreCase)).ToArray()
        });
        TryDeleteManagedShaderFile(targetPath);
        BuildShaderList(updated);
    }

    private static void TryDeleteManagedShaderFile(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;

            string fullPath = Path.GetFullPath(path);
            string shadersDir = Path.GetFullPath(AppPaths.ShadersDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(shadersDir, StringComparison.OrdinalIgnoreCase))
                File.Delete(fullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn(nameof(SettingsWindow), $"Could not delete removed shader file '{path}'", ex);
        }
    }

    private void BuildShaderList(Preferences p)
    {
        string? previousSelected = (ShaderFilesCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        ShaderFilesCombo.Items.Clear();

        ComboBoxItem? reselect = null;
        foreach (string shaderPath in p.ShaderPaths)
        {
            var item = new ComboBoxItem { Content = Path.GetFileName(shaderPath), Tag = shaderPath };
            ToolTipService.SetToolTip(item, shaderPath);
            ShaderFilesCombo.Items.Add(item);
            if (string.Equals(shaderPath, previousSelected, StringComparison.OrdinalIgnoreCase))
                reselect = item;
        }

        ShaderFilesCombo.SelectedItem = reselect ?? ShaderFilesCombo.Items.FirstOrDefault();
        bool hasShaders = p.ShaderPaths.Count > 0;
        ShaderFilesCombo.IsEnabled = hasShaders;
        RemoveSelectedShaderButton.IsEnabled = ShaderFilesCombo.SelectedItem is ComboBoxItem;
        ClearShadersButton.IsEnabled = hasShaders;

        ShaderDefaultsPanel.Children.Clear();
        if (!hasShaders)
        {
            SetFadeVisible(ShaderDefaultsCard, false, _hasRefreshedOnce);
            return;
        }

        var defaultsSet = new HashSet<string>(p.DefaultShaderPaths, StringComparer.OrdinalIgnoreCase);
        foreach (string shaderPath in p.ShaderPaths)
        {
            string targetPath = shaderPath;
            var check = new CheckBox
            {
                Content = Path.GetFileNameWithoutExtension(targetPath),
                IsChecked = defaultsSet.Contains(targetPath),
                MinWidth = 0
            };
            ToolTipService.SetToolTip(check, targetPath);
            check.Click += (_, _) =>
            {
                bool enable = check.IsChecked == true;
                UpdatePref(cur =>
                {
                    var next = new List<string>(cur.DefaultShaderPaths);
                    next.RemoveAll(x => string.Equals(x, targetPath, StringComparison.OrdinalIgnoreCase));
                    if (enable)
                        next.Add(targetPath);
                    return cur with { DefaultShaderPaths = next };
                });
            };
            ShaderDefaultsPanel.Children.Add(check);
        }

        SetFadeVisible(ShaderDefaultsCard, true, _hasRefreshedOnce);
    }

    private void RefreshAudioDevicesAsync(string selectedDevice)
    {
        SyncAudioDeviceCombo(selectedDevice);
        int version = Interlocked.Increment(ref _audioRefreshVersion);
        _ = Task.Run(() =>
        {
            IReadOnlyList<AudioDeviceItem> devices = _getAudioDevices();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isClosed || version != Volatile.Read(ref _audioRefreshVersion))
                    return;

                _cachedAudioDevices = devices;
                SyncAudioDeviceCombo(_store.Current.AudioDevice);
            });
        });
    }

    private void SyncAudioDeviceCombo(string selectedDevice)
    {
        bool prevLoading = _loading;
        _loading = true;
        try
        {
            IReadOnlyList<AudioDeviceItem> devices = _cachedAudioDevices;
            AudioDeviceCombo.Items.Clear();

            ComboBoxItem? match = null;
            foreach (AudioDeviceItem device in devices)
            {
                var item = new ComboBoxItem { Content = device.Description, Tag = device.Name };
                AudioDeviceCombo.Items.Add(item);
                if (string.Equals(device.Name, selectedDevice, StringComparison.OrdinalIgnoreCase))
                    match = item;
            }

            if (match is null && !string.IsNullOrWhiteSpace(selectedDevice))
            {
                match = new ComboBoxItem { Content = $"{selectedDevice} (not connected)", Tag = selectedDevice };
                AudioDeviceCombo.Items.Add(match);
            }

            AudioDeviceCombo.SelectedItem = match ?? AudioDeviceCombo.Items.FirstOrDefault();
        }
        finally
        {
            _loading = prevLoading;
        }
    }

    private async void BrowseSubFont_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            picker.FileTypeFilter.Add(".ttf");
            picker.FileTypeFilter.Add(".otf");
            picker.FileTypeFilter.Add(".ttc");

            PickFileResult? file = await picker.PickSingleFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || _isClosed || !TrueTypeFontReader.IsSupportedFontFile(file.Path))
                return;

            Directory.CreateDirectory(AppPaths.FontsDirectory);
            string destPath = Path.Combine(AppPaths.FontsDirectory, Path.GetFileName(file.Path));
            if (!string.Equals(Path.GetFullPath(file.Path), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                File.Copy(file.Path, destPath, overwrite: true);

            string family = TrueTypeFontReader.TryGetFamilyName(destPath)
                ?? Path.GetFileNameWithoutExtension(destPath);

            _lastFontChangeUtcTicks = DateTime.UtcNow.Ticks;
            SetSubFontStatus(string.Empty);
            Preferences next = UpdatePref(p => p with { SubFont = family });
            SyncSubFontCombo(next.SubFont);
            UpdateRestartIndicators(next);
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Failed to import custom subtitle font", ex);
        }
    }

    private void RemoveSubFont_Click(object sender, RoutedEventArgs e)
    {
        if (SubFontCombo.SelectedItem is not ComboBoxItem { Content: string name })
            return;

        if (!_importedFontPaths.TryGetValue(name, out string? fontPath))
            return;

        try
        {
            string fullPath = Path.GetFullPath(fontPath);
            string fontsDir = Path.GetFullPath(AppPaths.FontsDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(fontsDir, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
                File.Delete(fullPath);

            _lastFontChangeUtcTicks = DateTime.UtcNow.Ticks;
            SetSubFontStatus($"Removed \"{name}\". Reload the player to refresh loaded fonts.");
            Preferences next = UpdatePref(p => p with { SubFont = Defaults.SubFont });
            SyncSubFontCombo(next.SubFont);
            UpdateRestartIndicators(next);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn(nameof(SettingsWindow), $"Could not remove custom font '{fontPath}'", ex);
            SetSubFontStatus($"\"{name}\" is currently in use. Reload or close Cero to remove it.");
        }
    }

    private void SetSubFontStatus(string message)
    {
        SubFontStatusText.Text = message;
        SubFontStatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void UpdateRemoveSubFontButton(string fontName) =>
        RemoveSubFontButton.IsEnabled = !string.IsNullOrWhiteSpace(fontName) && _importedFontPaths.ContainsKey(fontName);

    private void SubColorPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex })
        {
            Preferences next = UpdatePref(p => p with { SubColor = hex });
            _loading = true;
            try
            {
                SyncSubColorUi(next.SubColor);
            }
            finally
            {
                _loading = false;
            }
        }
    }

    private void SubColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_loading)
            return;

        global::Windows.UI.Color c = args.NewColor;
        string hex = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        UpdatePref(p => p with { SubColor = hex });
        UpdateSubColorDisplay(c, hex);
    }

    private void SyncSubColorUi(string hex)
    {
        global::Windows.UI.Color color = ParseHexColor(hex);
        SubColorPicker.Color = color;
        UpdateSubColorDisplay(color, $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}");
    }

    private void UpdateSubColorDisplay(global::Windows.UI.Color color, string argbHex)
    {
        SubColorSwatch.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(color);
        SubColorLabel.Text = argbHex.ToUpperInvariant() switch
        {
            "#FFFFFFFF" => "White",
            "#FFFFE066" => "Warm yellow",
            "#FF80E5FF" => "Soft cyan",
            "#FFCCCCCC" => "Light gray",
            _ when color.A == 0xFF => $"#{color.R:X2}{color.G:X2}{color.B:X2}",
            _ => argbHex.ToUpperInvariant()
        };
    }

    private static global::Windows.UI.Color ParseHexColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            string s = hex.Trim().TrimStart('#');
            if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
                return global::Windows.UI.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

            if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                return global::Windows.UI.Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        return global::Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
    }

    private void SyncSubFontCombo(string font)
    {
        bool prevLoading = _loading;
        _loading = true;
        try
        {
            _importedFontPaths.Clear();
            // Remove previously injected items that no longer exist on disk (keep 4 built-in presets).
            string[] builtIns = ["Segoe UI", "Arial", "Calibri", "Consolas"];
            SubFontCombo.Items.Clear();
            foreach (string name in builtIns)
                SubFontCombo.Items.Add(new ComboBoxItem { Content = name });

            if (Directory.Exists(AppPaths.FontsDirectory))
            {
                foreach (string fontPath in Directory.EnumerateFiles(AppPaths.FontsDirectory))
                {
                    if (!TrueTypeFontReader.IsSupportedFontFile(fontPath))
                        continue;

                    string? customFamily = TrueTypeFontReader.TryGetFamilyName(fontPath);
                    if (string.IsNullOrWhiteSpace(customFamily))
                        continue;

                    _importedFontPaths[customFamily] = fontPath;
                    bool exists = SubFontCombo.Items.OfType<ComboBoxItem>()
                        .Any(i => string.Equals(i.Content as string, customFamily, StringComparison.OrdinalIgnoreCase));
                    if (!exists)
                        SubFontCombo.Items.Add(new ComboBoxItem { Content = customFamily });
                }
            }

            ComboBoxItem? match = SubFontCombo.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Content as string, font, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                match = new ComboBoxItem { Content = font };
                SubFontCombo.Items.Add(match);
            }

            SubFontCombo.SelectedItem = match;
            UpdateRemoveSubFontButton(match.Content as string ?? font);
        }
        finally
        {
            _loading = prevLoading;
        }
    }
}

