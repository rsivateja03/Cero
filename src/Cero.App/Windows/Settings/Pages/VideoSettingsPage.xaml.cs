using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class VideoSettingsPage : UserControl, ISettingsPage
{
    private readonly SettingsPageControls _controls = new();
    private SettingsPageContext? _ctx;

    public VideoSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;

        VideoOutputCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(VideoOutputCombo, out VideoOutputMode mode))
            {
                Preferences updated = ctx.UpdatePref(p => p with { VideoOutput = mode });
                UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
            }
        };
        VideoProfileCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(VideoProfileCombo, out VideoProfileMode mode))
                ctx.UpdatePref(p => p with { VideoProfile = mode });
        };
        HwDecCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(HwDecCombo, out HwDecodeMode mode))
                ctx.UpdatePref(p => p with { HwDecode = mode });
        };
        DeinterlaceCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(DeinterlaceCombo, out DeinterlaceMode mode))
                ctx.UpdatePref(p => p with { Deinterlace = mode });
        };
        HdrToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { HdrPassthrough = HdrToggle.IsOn });
        HdrComputePeakToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { HdrComputePeak = HdrComputePeakToggle.IsOn });
        ToneMappingCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(ToneMappingCombo, out ToneMapping tone))
                ctx.UpdatePref(p => p with { ToneMapping = tone });
        };
        BlurVideoEdgesToggle.Toggled += (_, _) =>
        {
            Preferences updated = ctx.UpdatePref(p => p with { BlurVideoEdges = BlurVideoEdgesToggle.IsOn });
            UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
        };
        _controls.WireSlider(ctx, EdgeBlurRadiusSlider, EdgeBlurRadiusValue, v => $"{(int)Math.Round(v)}",
            (p, v) => p with { EdgeBlurRadius = (int)Math.Round(v) });
        DisplayResampleToggle.Toggled += (_, _) =>
        {
            Preferences updated = ctx.UpdatePref(p => p with { DisplayResample = DisplayResampleToggle.IsOn });
            UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
        };
        InterpolationToggle.Toggled += (_, _) =>
        {
            Preferences updated = ctx.UpdatePref(p => p with { Interpolation = InterpolationToggle.IsOn });
            UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
        };
        InterpolationFilterCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(InterpolationFilterCombo, out InterpolationFilter filter))
                ctx.UpdatePref(p => p with { InterpolationFilter = filter });
        };

        Preferences defaults = SettingsPageHelpers.Defaults;
        _controls.TrackReset(VideoOutputReset, p => p.VideoOutput == defaults.VideoOutput,
            p => p with { VideoOutput = defaults.VideoOutput });
        _controls.TrackReset(VideoProfileReset, p => p.VideoProfile == defaults.VideoProfile,
            p => p with { VideoProfile = defaults.VideoProfile });
        _controls.TrackReset(HwDecReset, p => p.HwDecode == defaults.HwDecode,
            p => p with { HwDecode = defaults.HwDecode });
        _controls.TrackReset(DeinterlaceReset, p => p.Deinterlace == defaults.Deinterlace,
            p => p with { Deinterlace = defaults.Deinterlace });
        _controls.TrackReset(HdrReset, p => p.HdrPassthrough == defaults.HdrPassthrough,
            p => p with { HdrPassthrough = defaults.HdrPassthrough });
        _controls.TrackReset(HdrComputePeakReset, p => p.HdrComputePeak == defaults.HdrComputePeak,
            p => p with { HdrComputePeak = defaults.HdrComputePeak });
        _controls.TrackReset(ToneMappingReset, p => p.ToneMapping.ResolveFor(p.VideoOutput) == defaults.ToneMapping,
            p => p with { ToneMapping = defaults.ToneMapping });
        _controls.TrackReset(BlurVideoEdgesReset, p => p.BlurVideoEdges == defaults.BlurVideoEdges,
            p => p with { BlurVideoEdges = defaults.BlurVideoEdges });
        _controls.TrackReset(EdgeBlurRadiusReset, p => p.EdgeBlurRadius == defaults.EdgeBlurRadius,
            p => p with { EdgeBlurRadius = defaults.EdgeBlurRadius });
        _controls.TrackReset(DisplayResampleReset, p => p.DisplayResample == defaults.DisplayResample,
            p => p with { DisplayResample = defaults.DisplayResample });
        _controls.TrackReset(InterpolationReset, p => p.Interpolation == defaults.Interpolation,
            p => p with { Interpolation = defaults.Interpolation });
        _controls.TrackReset(InterpolationFilterReset, p => p.InterpolationFilter == defaults.InterpolationFilter,
            p => p with { InterpolationFilter = defaults.InterpolationFilter });
    }

    public void Refresh(Preferences p)
    {
        SettingsPageHelpers.SelectTag(VideoOutputCombo, p.VideoOutput.ToString());
        SettingsPageHelpers.SelectTag(VideoProfileCombo, p.VideoProfile.ToString());
        SettingsPageHelpers.SelectTag(HwDecCombo, p.HwDecode.ToString());
        SettingsPageHelpers.SelectTag(DeinterlaceCombo, p.Deinterlace.ToString());
        HdrToggle.IsOn = p.HdrPassthrough;
        HdrComputePeakToggle.IsOn = p.HdrComputePeak;
        SettingsPageHelpers.SelectTag(ToneMappingCombo, p.ToneMapping.ResolveFor(p.VideoOutput).ToString());
        BlurVideoEdgesToggle.IsOn = p.BlurVideoEdges;
        EdgeBlurRadiusSlider.Value = p.EdgeBlurRadius;
        DisplayResampleToggle.IsOn = p.DisplayResample;
        InterpolationToggle.IsOn = p.Interpolation;
        SettingsPageHelpers.SelectTag(InterpolationFilterCombo, p.InterpolationFilter.ToString());
        BuildShaderList(p);
    }

    public void UpdateResetButtons(Preferences p) => _controls.UpdateResetButtons(p);

    public void UpdateConditionalCards(Preferences p, bool animate)
    {
        if (_ctx is not { } ctx)
            return;

        bool supportsEdgeBlur = p.VideoOutput == VideoOutputMode.GpuNext;
        BlurVideoEdgesCard.IsEnabled = supportsEdgeBlur;
        BlurVideoEdgesCard.Opacity = supportsEdgeBlur ? 1.0 : 0.55;
        BlurVideoEdgesCard.Description = supportsEdgeBlur
            ? "Fills black letterbox and pillarbox bars with a blurred copy of the video."
            : "Requires Video renderer set to gpu-next (reload player after switching).";
        ctx.SetFadeVisible(EdgeBlurRadiusCard, supportsEdgeBlur && p.BlurVideoEdges, animate);

        ctx.RunSuppressed(() =>
        {
            foreach (object? rawItem in ToneMappingCombo.Items)
            {
                if (rawItem is ComboBoxItem item &&
                    item.Tag is string tag &&
                    Enum.TryParse(tag, out ToneMapping tone))
                {
                    item.Visibility = tone.IsSupportedBy(p.VideoOutput) ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            SettingsPageHelpers.SelectTag(ToneMappingCombo, p.ToneMapping.ResolveFor(p.VideoOutput).ToString());
        });

        ToneMappingCard.Description = p.VideoOutput == VideoOutputMode.GpuNext
            ? "Algorithm used when converting HDR video for SDR displays. Auto selects spline on gpu-next."
            : "Auto selects bt.2390 on gpu. spline and bt.2446a require gpu-next.";

        bool canInterpolate = p.DisplayResample;
        InterpolationCard.IsEnabled = canInterpolate;
        InterpolationCard.Opacity = canInterpolate ? 1.0 : 0.55;
        InterpolationCard.Description = canInterpolate
            ? "Blends frames for smoother motion on mismatched refresh rates."
            : "Requires Sync to display refresh rate enabled.";

        bool filterActive = canInterpolate && p.Interpolation;
        InterpolationFilterCard.IsEnabled = filterActive;
        InterpolationFilterCard.Opacity = filterActive ? 1.0 : 0.55;
        InterpolationFilterCard.Description = filterActive
            ? "Temporal filter (tscale) used when blending frames. Oversample reduces judder without heavy smoothing."
            : "Requires Motion interpolation enabled.";
    }

    public void UpdateSliderLabels() => _controls.UpdateSliderLabels();

    public void SetRestartBadges(bool outputDirty, bool profileDirty, bool animate)
    {
        if (_ctx is not { } ctx)
            return;

        ctx.SetFadeVisible(VideoOutputRestartBadge, outputDirty, animate);
        ctx.SetFadeVisible(VideoProfileRestartBadge, profileDirty, animate);
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not null)
            _controls.HandleResetClick(sender, _ctx);
    }

    private async void AddShader_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx)
            return;

        try
        {
            var picker = new FileOpenPicker(ctx.OwnerWindowId);
            picker.FileTypeFilter.Add(".glsl");
            picker.FileTypeFilter.Add(".hook");

            IReadOnlyList<PickFileResult> files = await picker.PickMultipleFilesAsync();
            if (files.Count == 0 || ctx.IsClosed())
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

            Preferences updated = ctx.Store.Update(p =>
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
        if (_ctx is not { } ctx)
            return;

        IReadOnlyList<string> existing = ctx.Store.Current.ShaderPaths;
        Preferences updated = ctx.Store.Update(p => p with { ShaderPaths = [], DefaultShaderPaths = [] });
        foreach (string path in existing)
            TryDeleteManagedShaderFile(path);

        BuildShaderList(updated);
    }

    private void RemoveSelectedShader_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx || ShaderFilesCombo.SelectedItem is not ComboBoxItem { Tag: string targetPath })
            return;

        Preferences updated = ctx.Store.Update(cur => cur with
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
        if (_ctx is not { } ctx)
            return;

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
            ctx.SetFadeVisible(ShaderDefaultsCard, false, ctx.HasRefreshedOnce());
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
                ctx.UpdatePref(cur =>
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

        ctx.SetFadeVisible(ShaderDefaultsCard, true, ctx.HasRefreshedOnce());
    }
}

