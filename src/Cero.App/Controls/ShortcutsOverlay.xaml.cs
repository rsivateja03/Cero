using Microsoft.UI.Xaml.Controls;
using Cero.Core.Preferences;

namespace Cero.App.Controls;

/// <summary>In-player keyboard shortcuts reference overlay (?), paired with <see cref="StatsOverlay"/>.</summary>
public sealed partial class ShortcutsOverlay : UserControl
{
    private Func<Preferences>? _getPreferences;
    private Action? _onOpened;
    private Action? _onClosed;
    private Preferences? _lastPopulatedPreferences;

    public bool IsOpen { get; private set; }

    public ShortcutsOverlay()
    {
        InitializeComponent();
    }

    public void Configure(Func<Preferences> getPreferences, Action onOpened, Action onClosed)
    {
        _getPreferences = getPreferences ?? throw new ArgumentNullException(nameof(getPreferences));
        _onOpened = onOpened ?? throw new ArgumentNullException(nameof(onOpened));
        _onClosed = onClosed ?? throw new ArgumentNullException(nameof(onClosed));
    }

    public void Toggle()
    {
        if (IsOpen)
        {
            HideIfOpen();
            return;
        }

        if (_getPreferences is null)
            return;

        IsOpen = true;
        _onOpened?.Invoke();
        Preferences prefs = _getPreferences();
        if (!ReferenceEquals(prefs, _lastPopulatedPreferences))
        {
            ShortcutOverlayBuilder.Populate(ShortcutsOverlayLeft, ShortcutsOverlayRight, prefs);
            _lastPopulatedPreferences = prefs;
        }
        ShortcutsOverlayCard.IsHitTestVisible = true;
        ShortcutsOverlayCard.Opacity = 1;
    }

    public void InvalidateCache()
    {
        _lastPopulatedPreferences = null;
        if (IsOpen && _getPreferences is not null)
        {
            Preferences prefs = _getPreferences();
            ShortcutOverlayBuilder.Populate(ShortcutsOverlayLeft, ShortcutsOverlayRight, prefs);
            _lastPopulatedPreferences = prefs;
        }
    }

    public bool HideIfOpen()
    {
        if (!IsOpen)
            return false;

        IsOpen = false;
        ShortcutsOverlayCard.IsHitTestVisible = false;
        ShortcutsOverlayCard.Opacity = 0;
        _onClosed?.Invoke();
        return true;
    }
}

