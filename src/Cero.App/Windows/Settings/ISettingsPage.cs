using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings;

/// <summary>Common lifecycle contract implemented by each SettingsWindow tab page.</summary>
internal interface ISettingsPage
{
    void Refresh(Preferences p);
    void UpdateResetButtons(Preferences p);
    void UpdateConditionalCards(Preferences p, bool animate);
    void UpdateSliderLabels();
}

