using Avalonia.Input;

namespace AssetsManager.Utils
{
    /// <summary>
    /// Centralized shortcut keys for the application.
    /// </summary>
    public static class ShortKeys
    {
        public static readonly KeyGesture NextDifference = new(Key.Down, KeyModifiers.Alt);
        public static readonly KeyGesture PreviousDifference = new(Key.Up, KeyModifiers.Alt);
        public static readonly KeyGesture NextFile = new(Key.Right, KeyModifiers.Alt);
        public static readonly KeyGesture PreviousFile = new(Key.Left, KeyModifiers.Alt);
    }
}
