// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using Weims.Core;

namespace Weims.Manager;

/// <summary>
/// A question or a notice, drawn as the Manager draws its cards: rounded, in the current theme's colours (which it
/// follows if the theme changes while it is open), and with every text, its buttons' included, in the Manager's
/// language rather than Windows' (MessageBox takes Windows' for its buttons). In a question Cancel has the focus, so
/// Enter does nothing harmful; Esc cancels too. A notice has one button, which Enter and Esc both press.
/// </summary>
public partial class ConfirmDialog : Window
{
    /// <summary>What the dialog is: a question before something that cannot be taken back, another question, or a notice.</summary>
    public enum Kind { Danger, Question, Notice }

    public ConfirmDialog(string heading, string body, string confirm, string cancel) : this(heading, body, confirm, cancel, Kind.Danger) { }

    public ConfirmDialog(string heading, string body, string confirm, string? cancel, Kind kind)
    {
        InitializeComponent();
        Heading.Text = heading; Body.Text = body; ConfirmButton.Content = confirm; CancelButton.Content = cancel;
        Title = heading;
        if (kind != Kind.Danger)
        {
            ConfirmButton.Style = (Style)FindResource("Primary");
            Mark.SetResourceReference(BackgroundProperty, "PrimaryFill");
            MarkText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "OnAccent");
            MarkText.Text = kind == Kind.Question ? "?" : "!";
        }
        if (kind == Kind.Notice || cancel == null)
        {
            CancelButton.Visibility = Visibility.Collapsed; ConfirmButton.Margin = new Thickness(0);
            ConfirmButton.IsDefault = true; ConfirmButton.IsCancel = true;
            Loaded += (_, _) => ConfirmButton.Focus();
        }
        else Loaded += (_, _) => CancelButton.Focus();
        // The card can be dragged by any place that is not a button.
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove(); };
    }

    /// <summary>Asks over <paramref name="owner"/> before something that cannot be taken back, and answers whether the person confirmed.</summary>
    public static bool Ask(Window owner, string heading, string body, string confirm, string cancel) => Ask(owner, heading, body, confirm, cancel, Kind.Danger);

    public static bool Ask(Window owner, string heading, string body, string confirm, string cancel, Kind kind)
    {
        var dialog = new ConfirmDialog(heading, body, confirm, cancel, kind) { Owner = owner };
        return dialog.ShowDialog() == true;
    }

    /// <summary>Tells the person something over <paramref name="owner"/> (or the Manager's main window), with one button.</summary>
    public static void Tell(Window? owner, string heading, string body)
    {
        var dialog = new ConfirmDialog(heading, body, Text.Get("好", "OK", "OK"), null, Kind.Notice);
        if ((owner ?? Application.Current?.MainWindow) is { IsLoaded: true } parent && parent != dialog) dialog.Owner = parent;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.ShowDialog();
    }

    void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;
    void Cancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
