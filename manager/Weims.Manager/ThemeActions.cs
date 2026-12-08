// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Weims.Core;

namespace Weims.Manager;

public partial class MainWindow
{
    bool changingTheme;
    void ChangeTheme(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || changingTheme || ThemePicker.SelectedValue is not string choice) return;
        var app = (App)Application.Current;
        changingTheme = true;
        try
        {
            // The custom appearance with no picture yet asks for one first; without one it is not chosen.
            if (choice == "custom" && !File.Exists(CustomBackground.PathIn(vm.DataDirectory)) && !ChoosePicture())
            {
                ThemePicker.SelectedValue = app.Theme; return;
            }
            UseTheme(choice);
        }
        catch (Exception ex) { ThemePicker.SelectedValue = app.Theme; vm.Message = ex.Message; }
        finally { changingTheme = false; ShowThemeChoice(); }
    }

    /// <summary>Another picture for the custom appearance, which it then shows.</summary>
    void ChangePicture(object sender, RoutedEventArgs e)
    {
        if (!ChoosePicture()) return;
        changingTheme = true;
        try { UseTheme("custom"); }
        catch (Exception ex) { vm.Message = ex.Message; }
        finally { changingTheme = false; ShowThemeChoice(); }
    }

    void UseTheme(string choice)
    {
        var app = (App)Application.Current;
        app.ApplyTheme(choice);
        if (app.Theme != choice)
        {
            // The picture was there but could not be read after all.
            vm.Message = Text.Get("无法读取背景图片，已改用浅色外观。", "The background picture cannot be read. The Light appearance is used instead.", "背景画像を読み込めないため、ライトの外観にしました。");
            ThemePicker.SelectedValue = app.Theme;
        }
        else vm.Message = Text.Get("外观已切换，无需重启。", "Appearance updated. No restart needed.", "外観を変更しました。再起動は不要です。");
        File.WriteAllText(Path.Combine(vm.DataDirectory, App.ThemeFile), app.Theme);
        app.SyncShortcutIcons();
    }

    /// <summary>Asks for a picture and keeps a copy of it; false where none was chosen or it cannot be used.</summary>
    bool ChoosePicture()
    {
        var dialog = new OpenFileDialog
        {
            Title = Text.Get("选择背景图片", "Choose a background picture", "背景画像を選択"),
            Filter = Text.Get("图片", "Pictures", "画像") + "|" + CustomBackground.DialogFilter + "|" + Text.Get("所有文件", "All files", "すべてのファイル") + "|*.*",
        };
        if (dialog.ShowDialog(this) != true) return false;
        try { CustomBackground.Import(dialog.FileName, vm.DataDirectory); return true; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ConfirmDialog.Tell(this, Text.Get("无法使用这张图片", "This picture cannot be used", "この画像は使用できません"), ex.Message);
            return false;
        }
    }

    /// <summary>
    /// The picker shows the appearance in use, its name in the present language, and the picture button is there
    /// with the custom appearance only.
    /// </summary>
    void ShowThemeChoice()
    {
        var app = (App)Application.Current;
        bool was = changingTheme; changingTheme = true;
        // Chosen again, so that the closed picker takes the item's text in the present language.
        try { ThemePicker.SelectedItem = null; ThemePicker.SelectedItem = ThemePicker.Items.Cast<ComboBoxItem>().First(item => Equals(item.Tag, app.Theme)); }
        finally { changingTheme = was; }
        PictureButton.Visibility = app.Theme == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }
}
