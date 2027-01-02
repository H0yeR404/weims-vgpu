// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Weims.Core;
using Guest = Weims.Core.Arm64Control.Guest;
using static Weims.Core.Arm64Control;

namespace Weims.Manager;

public partial class Arm64Window : Window
{
    readonly string runtime, profile;
    bool busy, waitingForPower;
    public string? SelectedName => (Guests.SelectedItem as Guest)?.Name;
    Arm64Machines Machines => new(runtime, profile);
    string Label(string key) => (string)FindResource(key);

    public Arm64Window(string runtime, string profile)
    {
        this.runtime = runtime;
        this.profile = profile;
        InitializeComponent();
        Ipsw.ItemsSource = new[] { "latest", "27", "27.2.1" };
        Ipsw.SelectedIndex = 0;
        SourceInitialized += (_, _) => ((App)Application.Current).ApplyTitleBar(this);
        // Closing the dialog leaves the controller to finish first boot or shutdown.
        // Keep a restore modal until the new disk and registry are complete.
        Closing += (_, e) => e.Cancel = busy && !waitingForPower;
        // A dialog can be opened before the runtime exists. Nothing runs on open.
        try { Plan("list"); }
        catch (Exception) { Form.IsEnabled = false; Status.Text = Label("ArmMissing"); }
    }

    ProcessStartInfo Plan(params string[] args)
        => Arm64Control.Plan([..args, "--runtime", runtime, "--data-dir", profile], AppContext.BaseDirectory);

    void BrowseImage(object sender, RoutedEventArgs e)
    {
        var file = new OpenFileDialog { Filter = "IPSW|*.ipsw" };
        if (file.ShowDialog(this) == true) Ipsw.Text = file.FileName;
    }
    void BrowseFolder(object sender, RoutedEventArgs e)
    {
        var folder = new OpenFolderDialog();
        if (folder.ShowDialog(this) == true) ParentPath.Text = folder.FolderName;
    }

    public void ShowGuests(Guest[] guests, string? preferred = null)
    {
        Guests.ItemsSource = guests;
        Guests.SelectedItem = guests.FirstOrDefault(g => g.Name == preferred) ?? guests.FirstOrDefault();
        UpdateActions();
        if (guests.Length == 0) Selection.Text = Label("ArmNone");
    }
    void Choose(object sender, SelectionChangedEventArgs e) => UpdateActions();
    void UpdateActions()
    {
        var guest = Guests.SelectedItem as Guest;
        StartButton.IsEnabled = guest != null && CanStart(guest, (Guest[])Guests.ItemsSource);
        ShutdownButton.IsEnabled = guest?.State == "running";
        ToolsButton.IsEnabled = guest?.State == "running" && File.Exists(ToolsPath(AppContext.BaseDirectory));
        var accelerator = guest is { State: "running" } ? guest.Accelerator switch
        {
            "rootstock" => " · Rootstock", "tcg" => " · TCG", _ => ""
        } : "";
        Selection.Text = guest == null ? "" : Label(guest.State switch
        {
            "running" => "S184", "stopped" => "S183", _ => "S186"
        }) + accelerator + " · " + guest.Dir;
    }

    async Task<Guest[]> ReadGuests() => ParseGuests(await RunHidden(Plan("list")));
    async Task Work(Func<Task> action, string status = "ArmRunning", bool power = false)
    {
        if (busy) return;
        busy = true;
        waitingForPower = power;
        Form.IsEnabled = false;
        Activity.IsIndeterminate = true;
        Status.Text = Label(status);
        try
        {
            await action();
            if (!IsLoaded) return;
            string? preferred = (Guests.SelectedItem as Guest)?.Name;
            ShowGuests(await ReadGuests(), preferred);
            Status.Text = "";
        }
        catch (Exception ex)
        {
            ShowGuests([]);
            Selection.Text = "";
            Status.Text = ex is InvalidOperationException ? Label("ArmStale") :
                status == "ArmToolsSending" ? Label("ArmToolsFailed") : Label("ArmFailed") + " " + ex.Message;
        }
        finally { Activity.IsIndeterminate = busy = waitingForPower = false; Activity.Value = 0; Form.IsEnabled = true; }
    }
    async void Refresh(object sender, RoutedEventArgs e) => await Work(() => Task.CompletedTask);

    ProcessStartInfo CreatePlan(string name, string path)
    {
        // Older runtimes know only the default policy.
        var limit = (int)RootstockLimit.SelectedItem;
        string[] advanced = limit == 8 ? [] : ["--rootstock-cpu-limit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        return Plan(["create", "--name", name, "--destination", path, "--ipsw", Ipsw.Text.Trim(),
            "--disk-gib", Disk.Text.Trim(), "--cpus", Cpus.Text.Trim(), "--memory-gib", Memory.Text.Trim(),
            "--network", Network.IsChecked == true ? "true" : "false", "--audio", "true", ..advanced]);
    }

    async void CreateGuest(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var name = VmName.Text.Trim();
        var folder = ParentPath.Text.Trim();
        if (!Path.IsPathFullyQualified(folder)) { Status.Text = Label("S173"); return; }
        var path = Path.Combine(folder, name);
        ProcessStartInfo plan;
        try { plan = CreatePlan(name, path); }
        catch (Exception) { Status.Text = Label("ArmInvalid"); return; }
        if (Directory.Exists(path) || File.Exists(path)) { Status.Text = Label("S174"); return; }
        if (!ConfirmDialog.Ask(this, Label("S27"), $"{path}\n{Ipsw.Text.Trim()}\n\n{Label("ArmCreateInfo")}",
            Label("S27"), Label("S75"), ConfirmDialog.Kind.Question)) return;
        await Work(async () =>
        {
            if ((await ReadGuests()).Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new IOException(Label("S174"));
            await RunHidden(plan, new Progress<int>(percent =>
            {
                if (!busy) return;
                Status.Text = $"{Label("ArmRestoreStep")} {percent}%";
                Activity.IsIndeterminate = false;
                Activity.Value = percent;
            }));
            await Machines.Initialize(name);
        });
        if (Status.Text == "")
        {
            Guests.SelectedItem = ((Guest[])Guests.ItemsSource).FirstOrDefault(g => g.Name == name);
            Status.Text = Label("ArmCreated");
        }
    }
    async void InstallTools(object sender, RoutedEventArgs e)
    {
        if (busy || Guests.SelectedItem is not Guest { State: "running" } selected) return;
        if (!ConfirmDialog.Ask(this, Label("G12"), $"{selected.Name}\n{selected.Dir}\n\n{Label("ArmToolsConfirm")}",
            Label("ArmToolsSend"), Label("S75"), ConfirmDialog.Kind.Question)) return;
        bool pairing = false;
        await Work(async () =>
        {
            if (IsLoaded) pairing = await Machines.Install(selected);
        }, "ArmToolsSending");
        if (IsLoaded && Status.Text == "") Status.Text = Label(pairing ? "ArmPairSent" : "ArmToolsSent");
    }
    async void StartGuest(object sender, RoutedEventArgs e)
    {
        if (busy || Guests.SelectedItem is not Guest selected) return;
        if (!ConfirmDialog.Ask(this, Label("S24"), $"{selected.Name}\n{selected.Dir}\n\n{Label("ArmStarting")}",
            Label("S24"), Label("S75"), ConfirmDialog.Kind.Question)) return;
        await Power("start", selected, "ArmStarting");
    }
    async void ShutdownGuest(object sender, RoutedEventArgs e)
    {
        if (busy || Guests.SelectedItem is not Guest { State: "running" } selected) return;
        await Power("shutdown", selected, "ArmStopping");
    }

    Task Power(string action, Guest selected, string status) => Work(async () =>
    {
        if (action == "start")
        {
            if (IsLoaded) await Machines.Start(Arm64Machines.Project(selected));
            return;
        }
        var plan = Plan(action, "--name", selected.Name);
        using var gate = await GuardTarget(plan, selected);
        if (IsLoaded) await RunHidden(plan);
    }, status, power: true);
}
