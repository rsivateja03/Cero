using Microsoft.UI.Xaml.Controls;
using Cero.Core.Preferences;

namespace Cero.App.Controls;

/// <summary>In-player keyboard shortcuts reference overlay (?), paired with <see cref="StatsOverlay"/>.</summary>
public sealed partial class ShortcutsOverlay : UserControl
{
    private Func<Preferences>? _getPreferences;
    private Action? _onOpened;
    private Action? _onClosed;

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
        ShortcutOverlayBuilder.Populate(ShortcutsOverlayLeft, ShortcutsOverlayRight, _getPreferences());
        ShortcutsOverlayCard.IsHitTestVisible = true;
        ShortcutsOverlayCard.Opacity = 1;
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

