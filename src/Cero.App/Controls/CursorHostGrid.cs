using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Cero.App.Controls;

/// <summary>Grid exposing UIElement.ProtectedCursor without reflection so video-region cursors stay strictly scoped.</summary>
public sealed partial class CursorHostGrid : Grid
{
    public void SetCursor(InputCursor? cursor) => ProtectedCursor = cursor;
}

