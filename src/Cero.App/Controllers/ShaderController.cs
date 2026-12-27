using Microsoft.UI.Xaml.Controls;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Persistence;

namespace Cero.App.Controllers;

/// <summary>Owns per-session active GLSL shader state, default shader loading, cycling, and flyout menu items.</summary>
public sealed class ShaderController
{
    private readonly HashSet<string> _activeShaders = new(StringComparer.OrdinalIgnoreCase);
    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly PreferencesStore _preferencesStore;
    private readonly ToastController _toast;
    private readonly Action _onActiveChanged;

    public bool HasActiveShaders => _activeShaders.Count > 0;

    public ShaderController(
        IMediaEngine engine,
        PlayerSession session,
        PreferencesStore preferencesStore,
        ToastController toast,
        Action onActiveChanged)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(preferencesStore);
        ArgumentNullException.ThrowIfNull(toast);
        ArgumentNullException.ThrowIfNull(onActiveChanged);

        _engine = engine;
        _session = session;
        _preferencesStore = preferencesStore;
        _toast = toast;
        _onActiveChanged = onActiveChanged;
    }

    public void ApplyDefaults()
    {
        var prefs = _preferencesStore.Current;
        _activeShaders.Clear();
        foreach (string path in prefs.DefaultShaderPaths)
        {
            if (prefs.ShaderPaths.Contains(path, StringComparer.OrdinalIgnoreCase) && File.Exists(path))
                _activeShaders.Add(path);
        }

        SyncEngine(prefs.ShaderPaths);
    }

    public void PruneRemoved(IReadOnlyList<string> allowedPaths)
    {
        int beforeCount = _activeShaders.Count;
        _activeShaders.IntersectWith(allowedPaths);
        if (_activeShaders.Count != beforeCount && _engine.IsInitialized)
            SyncEngine(allowedPaths);
    }

    public void Cycle()
    {
        var prefs = _preferencesStore.Current;
        if (!_session.HasMedia)
            return;

        if (prefs.ShaderPaths.Count == 0)
        {
            _toast.Show("No shaders imported", icon: AppIconId.Shaders);
            return;
        }

        int currentIdx = -1;
        for (int i = prefs.ShaderPaths.Count - 1; i >= 0; i--)
        {
            if (_activeShaders.Contains(prefs.ShaderPaths[i]))
            {
                currentIdx = i;
                break;
            }
        }

        _activeShaders.Clear();
        int nextIdx = currentIdx + 1;
        if (nextIdx >= prefs.ShaderPaths.Count)
        {
            _engine.SetShaders(false, []);
            _onActiveChanged();
            _toast.Show("Shaders: Off", icon: AppIconId.Shaders);
            return;
        }

        string nextPath = prefs.ShaderPaths[nextIdx];
        _activeShaders.Add(nextPath);
        _engine.SetShaders(true, (string[])[nextPath]);
        _onActiveChanged();
        _toast.Show($"Shader: {Path.GetFileNameWithoutExtension(nextPath)}", icon: AppIconId.Shaders);
    }

    public void PopulateItems(IList<MenuFlyoutItemBase> items)
    {
        items.Clear();

        var prefs = _preferencesStore.Current;
        if (prefs.ShaderPaths.Count == 0)
        {
            items.Add(new MenuFlyoutItem
            {
                Text = "No shaders imported (add in Settings)",
                IsEnabled = false
            });
            return;
        }

        var offItem = new ToggleMenuFlyoutItem
        {
            Text = "Off",
            IsChecked = _activeShaders.Count == 0
        };
        offItem.Click += (_, _) =>
        {
            _activeShaders.Clear();
            _engine.SetShaders(false, []);
            _onActiveChanged();
            _toast.Show("Shaders: Off", icon: AppIconId.Shaders);
        };
        items.Add(offItem);
        items.Add(new MenuFlyoutSeparator());

        // Stackable checkboxes: users can enable multiple shaders at once or clear via Off.
        foreach (string shaderPath in prefs.ShaderPaths)
        {
            string targetPath = shaderPath;
            string displayName = Path.GetFileNameWithoutExtension(targetPath);
            var item = new ToggleMenuFlyoutItem
            {
                Text = displayName,
                IsChecked = _activeShaders.Contains(targetPath)
            };
            item.Click += (_, _) =>
            {
                bool enabled = !_activeShaders.Remove(targetPath);
                if (enabled)
                    _activeShaders.Add(targetPath);

                string[] ordered = SyncEngine(_preferencesStore.Current.ShaderPaths);
                _onActiveChanged();
                _toast.Show(
                    ordered.Length == 0
                        ? "Shaders: Off"
                        : (enabled ? $"Shader + {displayName}" : $"Shader − {displayName}"),
                    icon: AppIconId.Shaders);
            };
            items.Add(item);
        }
    }

    private string[] SyncEngine(IReadOnlyList<string> orderedPaths)
    {
        string[] ordered = orderedPaths.Where(p => _activeShaders.Contains(p)).ToArray();
        _engine.SetShaders(ordered.Length > 0, ordered);
        return ordered;
    }
}

