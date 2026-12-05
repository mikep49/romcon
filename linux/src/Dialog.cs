using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace RomCon
{
    /// <summary>Message boxes in the window's theme, in place of the Windows app's MessageBox.</summary>
    static class Dialog
    {
        /// <summary>
        /// Shows a message with buttons, the first of them the main one. Returns which was pressed, or -1 if the box was closed.
        /// Modal over <paramref name="owner"/> while that's on screen; otherwise a window of its own.
        /// </summary>
        public static Task<int> Show(Window owner, string text, params string[] buttons)
        {
            var done = new TaskCompletionSource<int>();
            int result = -1;
            var p = Palette.Current;
            bool modal = owner != null && owner.IsVisible;
            var window = new Window
            {
                Title = "RomCon",
                Icon = App.Icon,
                Width = 440,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = !modal,
                WindowStartupLocation = modal ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Background = new SolidColorBrush(p.Bg),
                FontFamily = Ui.Sans,
            };

            var message = new Caption(text, Ui.Body, Tone.Text, true) { Margin = new Thickness(24, 22, 24, 24) };
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(24, 14),
            };
            FlatButton first = null;
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                var button = new FlatButton
                {
                    Kind = i == 0 ? ButtonKind.Primary : ButtonKind.Outline,
                    Text = buttons[i],
                    Height = 32,
                    MinWidth = 80,
                };
                button.Click += (s, e) =>
                {
                    result = index;
                    window.Close();
                };
                row.Children.Add(button);
                first ??= button;
            }
            var footer = new Border { Background = new SolidColorBrush(p.Card), Child = row };
            DockPanel.SetDock(footer, Dock.Bottom);
            window.Content = new DockPanel { Children = { footer, message } };

            window.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) window.Close();
            };
            window.Opened += (s, e) =>
            {
                p.StyleTitleBar(window);
                first?.Focus();
            };
            window.Closed += (s, e) => done.TrySetResult(result);

            if (modal) window.ShowDialog(owner);
            else window.Show();
            return done.Task;
        }

        public static Task Info(Window owner, string text)
        {
            return Show(owner, text, "OK");
        }

        /// <summary>True if the user chose <paramref name="ok"/>.</summary>
        public static async Task<bool> Confirm(Window owner, string text, string ok = "OK", string cancel = "Cancel")
        {
            return await Show(owner, text, ok, cancel) == 0;
        }
    }
}
