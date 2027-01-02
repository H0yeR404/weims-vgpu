// SPDX-License-Identifier: GPL-2.0-or-later
// Runs the actual WPF views against isolated fixture files, never an existing VM.
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Weims.Core;
using Weims.Manager;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--display-contract", var screen]) return DisplayCheck(screen);
        if (args.Contains("--startup")) return StartupCheck(args);
        if (args.SequenceEqual(["--arm64-contract"])) return Arm64Check();
        // This harness pumps the Dispatcher instead of calling Application.Run.
        // Restore WPF's synchronization context for asynchronous selection events.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Text.Chinese = true;
        var output = Path.GetFullPath(args.FirstOrDefault() ?? "ui-evidence"); Directory.CreateDirectory(output);
        var fixture = Path.Combine(output, "fixture"); Directory.CreateDirectory(fixture);
        var app = new App { CreateStartupWindow = false, ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        try
        {
            string Touch(string name) { var p = Path.Combine(fixture, name); File.WriteAllText(p,"fixture"); return p; }
            var config = new VmConfig(Path.Combine(fixture,"demo","state","config.json"),new JsonObject { ["display_name"]="macOS Tahoe", ["lane"]="reims-graphics-pci" });
            config.Cpus=8; config.MemoryMiB=32768; config.Resolution="1920x1080"; config.Mac="52:54:00:12:34:56";
            config.Disk=Touch("current.qcow2"); config.OpenCore=Touch("OpenCore.img"); config.FirmwareCode=Touch("CODE.fd"); config.FirmwareVars=Touch("VARS.fd"); config.Rom=Touch("Graphics.rom"); config.Save();
            var model = new MainViewModel(Path.Combine(fixture,"preferences"), null);
            model.Engine.Qemu=Touch("qemu-system-x86_64.exe"); Touch("qemu-img.exe"); Touch("reims-vgpu-compile.exe"); model.Engine.RuntimeBin=fixture; model.Engine.Bios=fixture;
            model.Add(config.ConfigPath); model.CanEdit=true; model.Status="已停止";
            var w = new MainWindow(model, detectOnLoad: false); w.Show(); Pump();
            int checks=0;
            void Check(bool ok,string name) { if(!ok)throw new Exception(name); checks++; Console.WriteLine("PASS "+name); }
            Check(w.ActualWidth >= 960, "window loaded at supported size");
            var repo = Path.Combine(fixture, "checkout");
            var prefs = Path.Combine(fixture, "repo-prefs");
            var oldBin = Path.Combine(repo, "build", "weims-runtime");
            var previewBin = Path.Combine(repo, "build", "preview", "runtime");
            Check(new MainViewModel(prefs, repo).Engine.RuntimeBin == oldBin, "source setup accepts the earlier Intel layout");
            Directory.CreateDirectory(previewBin);
            File.WriteAllText(Path.Combine(previewBin, "weims-runtime.json"), "{}");
            Check(new MainViewModel(prefs, repo).Engine.RuntimeBin == previewBin, "source checkout selects the dual-architecture build");
            Directory.CreateDirectory(prefs);
            JsonFiles.Write(Path.Combine(prefs, "engine.json"), model.Engine);
            Check(new MainViewModel(prefs, repo).Engine.RuntimeBin == fixture, "existing runtime selection wins over a new build");
            // With no VM imported the overview card says so in its title, shows no state, and keeps the line below.
            var emptyModel = new MainViewModel(Path.Combine(fixture,"empty-preferences"), null);
            emptyModel.Engine.Qemu=model.Engine.Qemu; emptyModel.Engine.RuntimeBin=fixture; emptyModel.Engine.Bios=fixture; emptyModel.Page=0;
            var empty = new MainWindow(emptyModel, detectOnLoad: false); empty.Show(); emptyModel.Page=0; Pump();
            var emptyState = (FrameworkElement)VisualTreeHelper.GetParent((TextBlock)empty.FindName("StatusText"));
            Check(emptyModel.Selected == null && ((TextBlock)empty.FindName("VmNameText")).Text == "未导入虚拟机" && !emptyState.IsVisible && !((TextBlock)empty.FindName("VmSummaryText")).IsVisible
                && Descendants(empty).OfType<TextBlock>().Any(text => text.IsVisible && Equals(text.Text, empty.FindResource("S23"))), "with no VM imported the card's title says so, its state is hidden, the line below stays");
            Shot(empty, Path.Combine(output, "no-vm-overview.png")); empty.Close(); Pump();
            model.Page=0; Pump();
            Check(((TextBlock)w.FindName("VmNameText")).Text == model.Selected!.Name && ((FrameworkElement)VisualTreeHelper.GetParent((TextBlock)w.FindName("StatusText"))).IsVisible, "with a VM the card shows its name and its state");
            for(int i=0;i<8;i++) { model.Page=i; Pump(); Shot(w,Path.Combine(output,$"page-{i}.png")); }
            model.Page=1; Pump();
            Check(w.FindName("Qmp")==null,"QMP port is no longer a user setting");
            Check(w.FindName("MacModelPicker") is ComboBox models && models.Items.Count==2 && w.FindName("MacModelButton") is Button, "the hardware page offers the Mac models");
            var ssh=(TextBox)w.FindName("Ssh"); ssh.SetCurrentValue(TextBox.TextProperty,"not-a-port"); ssh.GetBindingExpression(TextBox.TextProperty)!.UpdateSource(); Pump();
            Check(Validation.GetHasError(ssh),"invalid port exposes inline WPF validation");
            model.Page=0; Pump(); bool rejected=false; try { model.Selected!.Validate(); }catch(InvalidDataException){rejected=true;}
            Check(rejected,"invalid field on inactive page blocks model validation");
            model.Page=1; Pump(); ssh.SetCurrentValue(TextBox.TextProperty,"2233"); ssh.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            model.Page=2; Pump(); var resolution=(ComboBox)w.FindName("Resolution"); resolution.SetCurrentValue(ComboBox.TextProperty,"2560x1440"); resolution.GetBindingExpression(ComboBox.TextProperty)!.UpdateSource();
            Check(w.FindName("DisplayMode")==null,"display mode is no longer a user setting");
            model.Page=MainWindow.UsbPage; Pump();
            HostUsbDevice Usb(string id, ushort product, string name, string service, string cls, byte code) => new(id, 0x1234, product, name, "", service, "", [cls], [code], true, true);
            var stick=Usb(@"USB\VID_1234&PID_0001\STICK", 1, "Test stick", "USBSTOR", "DiskDrive", 0x08);
            w.ShowUsb([stick, Usb(@"USB\VID_1234&PID_0002\HUB", 2, "Test hub", "USBHUB3", "USB", 0x09), Usb(@"USB\VID_1234&PID_0003\KEYS", 3, "Test keyboard", "HidUsb", "Keyboard", 0x03)],
                [new UsbSessionState(0, stick.InstanceId, "1234:0001", "Test stick", Environment.ProcessId, UsbSessionState.Connected, "", "", DateTime.UtcNow)], true); Pump();
            var usbRows=w.UsbRows.ToList();
            Check(usbRows.Count==2 && usbRows[0].Name=="Test stick" && usbRows[0].Given && usbRows[0].CanAct && usbRows[0].Port==0, "the USB page lists the PC's devices, hubs left out, and offers to give back the one the VM has");
            Check(!usbRows[1].CanAct && usbRows[1].State.Length>0 && ((FrameworkElement)w.FindName("UsbRepair")).Visibility==Visibility.Visible, "a keyboard is not offered and says why; an unfinished session offers the repair");
            w.ShowUsb([stick], [], false); Pump();
            Check(w.UsbRows.Count==1 && !w.UsbRows[0].Given && !w.UsbRows[0].CanAct && ((FrameworkElement)w.FindName("UsbRepair")).Visibility==Visibility.Collapsed, "a device the stopped VM does not have cannot be given until the VM runs");
            // U1: disks. A UAS disk is offered as a disk only; a stick either way, as a disk unless chosen otherwise; a disk given says so; giving it back asks to eject it first.
            var uasDisk=Usb(@"USB\VID_1234&PID_0004\UAS", 4, "Test enclosure", "UASPStor", "DiskDrive", 0x08);
            var camera=Usb(@"USB\VID_1234&PID_0005\CAM", 5, "Test camera", "usbvideo", "Camera", 0x0e);
            w.ShowUsb([stick, uasDisk, camera], [], false); Pump();
            var rowsU1=w.UsbRows.ToList();
            var pickers=Descendants(w).OfType<ComboBox>().Where(c=>c.DataContext is UsbRow).ToList();
            Check(rowsU1.Count==3 && rowsU1[1].State=="" && rowsU1[1].Mode==UsbSessionState.ModeDisk && rowsU1[1].ModeVisibility==Visibility.Collapsed,
                "U1 a USB 3 UAS disk is offered, with nothing against it, as a disk and with no choice");
            Check(rowsU1[0].ModeVisibility==Visibility.Visible && rowsU1[0].Mode==UsbSessionState.ModeDisk && rowsU1[2].ModeVisibility==Visibility.Collapsed && rowsU1[2].Mode==UsbSessionState.ModeUsb
                && pickers.Count(c=>c.IsVisible)==1 && pickers.Single(c=>c.IsVisible).Items.Count==2 && Equals(((ComboBoxItem)pickers.Single(c=>c.IsVisible).Items[0]).Content,"作为磁盘"),
                "U1 a stick shows the one choice of how it is given, a disk first; a camera is given as itself with no choice");
            pickers.Single(c=>c.IsVisible).SelectedIndex=1; Pump();
            Check(rowsU1[0].Mode==UsbSessionState.ModeUsb, "U1 choosing 'as a USB device' gives the stick as itself");
            Shot(w, Path.Combine(output, "zh-usb-disks.png"));
            w.ShowUsb([stick, uasDisk], [new UsbSessionState(1, uasDisk.InstanceId, "1234:0004", "Test enclosure", Environment.ProcessId, UsbSessionState.Connected, "", "", DateTime.UtcNow, UsbSessionState.ModeDisk)], false); Pump();
            var givenDisk=w.UsbRows.Single(r=>r.Device==uasDisk);
            Check(givenDisk.Given && givenDisk.GivenAsDisk && givenDisk.CanAct && givenDisk.Port==1 && givenDisk.State=="已作为磁盘交给虚拟机" && givenDisk.Action=="交回 Windows" && givenDisk.ModeVisibility==Visibility.Collapsed,
                "U1 a disk the VM has says it is given as a disk and offers to give it back");
            Shot(w, Path.Combine(output, "zh-usb-disk-given.png"));
            var ejectTexts=new List<string>();
            foreach (var lang in new[] { Language.Chinese, Language.English, Language.Japanese }) { Text.Current=lang; var q=MainWindow.EjectFirstQuestion; ejectTexts.AddRange([q.Heading, q.Body, q.Confirm]); }
            Text.Chinese=true;
            Check(ejectTexts.All(t=>t.Length>0) && ejectTexts.Distinct().Count()==9 && ejectTexts[1].Contains("推出") && ejectTexts[4].Contains("eject") && ejectTexts[7].Contains("取り出"),
                "U1 before a disk goes back the user is asked, in each language, whether it was ejected in macOS");
            var ejectDialog=new ConfirmDialog(MainWindow.EjectFirstQuestion.Heading, MainWindow.EjectFirstQuestion.Body, MainWindow.EjectFirstQuestion.Confirm, MainWindow.EjectFirstQuestion.Cancel, ConfirmDialog.Kind.Question) { Owner=w }; ejectDialog.Show(); Pump();
            Shot(ejectDialog, Path.Combine(output, "zh-usb-eject-question.png")); ejectDialog.Close(); Pump();
            model.Page=2; Pump();
            var save=Descendants(w).OfType<Button>().Single(b=>Equals(b.Content,"保存显示设置")); save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(VmConfig.Load(config.ConfigPath).Resolution=="2560x1440","display save accepts tested 1440p through actual button handler");
            Check(!((CheckBox)w.FindName("FreePointer")).IsEnabled,"unsupported free pointer disabled");
            var trackpad = (CheckBox)w.FindName("TrackpadGestures");
            Check(!trackpad.IsEnabled && trackpad.IsChecked == false && ((TextBlock)w.FindName("TrackpadHint")).Text.Contains("更新运行组件"), "an older runtime leaves trackpad gestures disabled with an update hint");
            Check(!VmConfig.Load(config.ConfigPath).Data.ContainsKey("trackpad_gestures"), "saving display settings with an old runtime does not opt the VM out");
            var systemKeys=(ComboBox)w.FindName("SystemKeys");
            Check(!systemKeys.IsEnabled && Equals(systemKeys.SelectedValue,"host") && ((TextBlock)w.FindName("SystemKeysHint")).Text.Contains("更新运行组件"),"system keys stay Windows's and cannot be changed for a runtime without them");
            Check(((CheckBox)w.FindName("Microphone")).IsChecked==false && !VmConfig.Load(config.ConfigPath).Data.ContainsKey("microphone"),"the microphone is off unless asked for, and saving display settings writes no key for it");
            Check(((Button)w.FindName("FullScreenButton")).Visibility==Visibility.Collapsed,"full-screen button hidden for a runtime without it");
            Check(((Button)w.FindName("ShutdownNowButton")).Visibility==Visibility.Collapsed,"shut-down-now button hidden for a runtime without it");
            Check(VmWindow.Find(Environment.ProcessId).Contains(new System.Windows.Interop.WindowInteropHelper(w).Handle),"a process's visible top-level window is found as a display window");
            model.CanEdit=false; Pump(); Check(!save.IsEnabled,"running-state configuration disabled");
            // Guest Tools: its own section on this page, usable while the VM runs, stored without touching other fields.
            bool Until(Func<bool> done) { for(int i=0;i<150&&!done();i++) { Pump(); System.Threading.Thread.Sleep(20); } return done(); }
            var integration=(CheckBox)w.FindName("IntegrationEnabled"); var clipboard=(CheckBox)w.FindName("ClipboardText"); var pair=(Button)w.FindName("PairButton"); var reset=(Button)w.FindName("ResetPairingButton");
            var integrationStatus=(TextBlock)w.FindName("IntegrationStatus"); var pairingPanel=(StackPanel)w.FindName("PairingPanel");
            Check(Until(()=>integrationStatus.Text=="集成：关闭") && integration.IsChecked==false && clipboard.IsChecked==true, "Guest Tools is off by default with clipboard text preselected");
            Check(integration.IsEnabled && !clipboard.IsEnabled, "the Guest Tools switch stays available while the VM configuration is locked; its clipboard option waits for it");
            Check(!pair.IsEnabled && !reset.IsEnabled && pairingPanel.Visibility==Visibility.Collapsed, "pairing needs a running VM with its broker; no code is shown");
            model.CanEdit=true;
            model.Selected!.Cpus=16;
            integration.SetCurrentValue(CheckBox.IsCheckedProperty,true); integration.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>integrationStatus.Text=="集成：已开启，随虚拟机启动") && integration.IsChecked==true, "switching Guest Tools on is shown at once");
            Check(VmConfig.Load(config.ConfigPath) is { IntegrationEnabled: true, Cpus: 8, Resolution: "2560x1440" }, "the switch is stored without an unsaved edit of another field");
            model.Selected.Cpus=8;
            clipboard.SetCurrentValue(CheckBox.IsCheckedProperty,false); clipboard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>VmConfig.Load(config.ConfigPath).ClipboardMode=="off" && clipboard.IsChecked==false && !model.Busy), "clipboard sharing can be switched off on its own");
            var pasteFiles=(CheckBox)w.FindName("ClipboardFiles");
            Check(pasteFiles.IsChecked==true && !pasteFiles.IsEnabled, "file copy and paste is preselected and waits for the clipboard switch");
            clipboard.SetCurrentValue(CheckBox.IsCheckedProperty,true); clipboard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>VmConfig.Load(config.ConfigPath).ClipboardMode=="text" && clipboard.IsChecked==true && !model.Busy), "and on again");
            Check(Until(()=>pasteFiles.IsEnabled), "with the clipboard shared, file copy and paste can be switched");
            pasteFiles.SetCurrentValue(CheckBox.IsCheckedProperty,false); pasteFiles.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>VmConfig.Load(config.ConfigPath) is { ClipboardFiles: false, ClipboardMode: "text" } && pasteFiles.IsChecked==false && !model.Busy), "file copy and paste can be switched off on its own");
            pasteFiles.SetCurrentValue(CheckBox.IsCheckedProperty,true); pasteFiles.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>VmConfig.Load(config.ConfigPath).ClipboardFiles && pasteFiles.IsChecked==true && !model.Busy), "and on again");
            // Shared folders: stored and shown at once, like the clipboard switch. The folder dialog itself is not driven here.
            var shareList=(ItemsControl)w.FindName("ShareList"); var uploadLimit=(TextBox)w.FindName("UploadLimit"); var uploadButton=(Button)w.FindName("UploadLimitButton");
            Check(shareList.Items.Count==0 && uploadLimit.Text=="0" && ((Button)w.FindName("AddShareButton")).IsEnabled, "no folder is shared at first and the upload limit shows its default, none");
            var sharedFolder=Path.Combine(fixture,"Work Files"); Directory.CreateDirectory(sharedFolder);
            Task.Run(()=>Integration.ApplyShares(model.Selected, [new ShareConfig(ShareConfig.SuggestName(sharedFolder, []), sharedFolder, false)], 0)).GetAwaiter().GetResult(); model.SharesChanged(); _ = model.Refresh();
            Check(Until(()=>shareList.Items.Count==1 && ((ShareRow)shareList.Items[0]).State=="虚拟机运行时共享") && (ShareRow)shareList.Items[0] is { Name: "Work Files", ReadOnly: false }, "a shared folder is listed under its own name, with when it is shared");
            Pump(); var rowReadOnly=Descendants(shareList).OfType<CheckBox>().Single();
            rowReadOnly.SetCurrentValue(CheckBox.IsCheckedProperty,true); rowReadOnly.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>VmConfig.Load(config.ConfigPath).Shares is [{ ReadOnly: true, Name: "Work Files" }] && !model.Busy && shareList.Items.Count==1 && ((ShareRow)shareList.Items[0]).ReadOnly), "ticking read-only is stored and shown");
            model.UploadLimitText="abc"; uploadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>model.Message.Contains("整数")) && VmConfig.Load(config.ConfigPath).UploadLimitMiB==0, "an upload limit that is no number is refused");
            model.UploadLimitText="30"; uploadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>VmConfig.Load(config.ConfigPath).UploadLimitMiB==30 && !model.Busy) && VmConfig.Load(config.ConfigPath).Cpus==8 && uploadLimit.Text=="30", "a changed upload limit is stored on its own");
            Pump(); Descendants(shareList).OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>VmConfig.Load(config.ConfigPath).Shares.Count==0 && shareList.Items.Count==0 && !model.Busy), "a folder can be taken out of the list again");
            // A broker with an open pairing window is played by a state file that names this test process, so that it reads as alive.
            void Broker(string? digits, bool open=true) => JsonFiles.Write(Integration.StatePath(config), new JsonObject { ["pid"]=Environment.ProcessId, ["started_utc"]=System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime().ToString("o"), ["heartbeat_utc"]=DateTime.UtcNow.ToString("o"), ["status"]="running", ["port"]=46412, ["fingerprint"]=new string('a',64), ["paired_users"]=new JsonArray(), ["pairing_until_utc"]=open?DateTime.UtcNow.AddMinutes(10).ToString("o"):null, ["pairing_digits"]=digits, ["pairing_user"]=digits==null?null:"hoyer" });
            var confirm=(Button)w.FindName("ConfirmPairingButton"); var decline=(Button)w.FindName("DeclinePairingButton"); var digitsText=(TextBlock)w.FindName("PairingDigits"); var prompt=(TextBlock)w.FindName("PairingPrompt");
            Broker(null); _ = model.Refresh();
            Check(Until(()=>pairingPanel.Visibility==Visibility.Visible && prompt.Text.Contains("正在等待 macOS")) && digitsText.Text=="" && !confirm.IsEnabled && !decline.IsEnabled && !pair.IsEnabled && reset.IsEnabled, "an open pairing window says what to do in macOS; there is nothing to answer yet");
            Broker("0427"); _ = model.Refresh();
            Check(Until(()=>digitsText.Text=="0427" && prompt.Text.Contains("hoyer")) && confirm.IsEnabled && decline.IsEnabled, "when a helper asks, its four digits and its macOS user are shown with the two answers");
            ((FrameworkElement)pairingPanel.Children[3]).BringIntoView(); Pump(); Shot(w,Path.Combine(output,"guest-tools-zh.png"));
            Broker(null, open:false); _ = model.Refresh();
            Check(Until(()=>pairingPanel.Visibility==Visibility.Collapsed && digitsText.Text=="" && pair.IsEnabled), "when pairing is over the number leaves the screen and pairing can be started again");
            var installButton=(Button)w.FindName("InstallToolsButton"); var installPrompt=(TextBlock)w.FindName("InstallPrompt");
            Check(!installButton.IsEnabled && installPrompt.Visibility==Visibility.Collapsed, "without the install image next to Manager, installing Guest Tools is not offered");
            var withTicket=JsonNode.Parse(File.ReadAllText(Integration.StatePath(config)))!.AsObject(); withTicket["heartbeat_utc"]=DateTime.UtcNow.ToString("o"); withTicket["install_until_utc"]=DateTime.UtcNow.AddMinutes(10).ToString("o");
            JsonFiles.Write(Integration.StatePath(config), withTicket); _ = model.Refresh();
            Check(Until(()=>installPrompt.Visibility==Visibility.Visible && installPrompt.Text.Contains("Install Weims Guest Tools")), "while the install disk is in the VM, Manager says what to do in macOS");
            Broker(null, open:false); _ = model.Refresh();
            Check(Until(()=>installPrompt.Visibility==Visibility.Collapsed), "the hint goes away once the install code is used or has expired");
            File.Delete(Integration.StatePath(config)); _ = model.Refresh();
            Check(Until(()=>!pair.IsEnabled && !reset.IsEnabled), "without a broker there is nothing to pair with");
            integration.SetCurrentValue(CheckBox.IsCheckedProperty,false); integration.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Until(()=>integrationStatus.Text=="集成：关闭" && !VmConfig.Load(config.ConfigPath).IntegrationEnabled && !model.Busy), "switching Guest Tools off is stored and shown");
            w.Width=960; w.Height=660; Pump(); Shot(w,Path.Combine(output,"display-minimum.png"));
            model.Page=6; Pump(); var preview=Descendants(w).OfType<Button>().Single(b=>Equals(b.Content,"预览启动参数")); preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(model.Details.Contains("resolution=2560x1440")&&model.Details.Contains("memory-backend-ram,id=ram,size=32768M,share=on")&&model.Details.Contains("<redacted>"),"UI preview shows the edited resolution and the shared RAM backend, and redacts the key");
            var wizard = new RecoveryWindow(model.Engine,null) { Owner=w }; wizard.Show(); Pump(); Shot(wizard,Path.Combine(output,"recovery-wizard.png")); wizard.Close();
            w.Close();
            JsonFiles.Write(Path.Combine(fixture, "weims-runtime.json"), new { format = 1, capabilities = new[] { "trackpad-gestures" }, qemu_bytes = new FileInfo(model.Engine.Qemu).Length });
            var padModel = new MainViewModel(Path.Combine(fixture, "trackpad-preferences"), null);
            padModel.Engine.Qemu = model.Engine.Qemu; padModel.Engine.Bios = fixture; padModel.Engine.RuntimeBin = fixture;
            padModel.Add(config.ConfigPath); padModel.Page = 2; padModel.CanEdit = true;
            var padWindow = new MainWindow(padModel, detectOnLoad: false); padWindow.Show(); Pump();
            var gestures = (CheckBox)padWindow.FindName("TrackpadGestures");
            Check(gestures.IsEnabled && gestures.IsChecked == true && ((TextBlock)padWindow.FindName("TrackpadHint")).Text.Contains("精确式触控板"), "the new runtime defaults to gestures independently of free pointer");
            gestures.BringIntoView(); Pump();
            Shot(padWindow, Path.Combine(output, "zh-trackpad.png"));
            var qemuPath = (TextBox)padWindow.FindName("QemuPath");
            var oldRuntime = Directory.CreateDirectory(Path.Combine(fixture, "older-runtime")).FullName;
            var oldQemu = Touch(Path.Combine(oldRuntime, "qemu-system-x86_64.exe"));
            Touch(Path.Combine(oldRuntime, "qemu-img.exe")); Touch(Path.Combine(oldRuntime, "reims-vgpu-compile.exe"));
            void EditQemu(string path, bool supported, bool enabled)
            {
                padModel.Page = 5; Pump();
                qemuPath.SetCurrentValue(TextBox.TextProperty, path); Pump();
                padModel.Page = 2; Pump();
                var plan = LaunchPlan.Build(padModel.Selected!, padModel.Engine, fixture, new string('x', 64), "preview", false, false);
                Check(padModel.Engine.Qemu == path && gestures.IsEnabled == supported && gestures.IsChecked == enabled &&
                    plan.Preview.Contains("usb-weims-trackpad") == enabled, $"manual QEMU path updates the switch and preview (supported={supported}, enabled={enabled})");
            }
            EditQemu(oldQemu, false, false);
            EditQemu(model.Engine.Qemu, true, true);
            Check(!padModel.Selected!.Data.ContainsKey("trackpad_gestures"), "editing the runtime path preserves the implicit default");
            var savePad = Descendants(padWindow).OfType<Button>().Single(b => Equals(b.Content, "保存显示设置"));
            gestures.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            EditQemu(oldQemu, false, false);
            EditQemu(model.Engine.Qemu, true, false);
            savePad.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(!VmConfig.Load(config.ConfigPath).TrackpadGestures, "saving display settings remembers an explicit opt-out");
            gestures.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            savePad.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(VmConfig.Load(config.ConfigPath).TrackpadGestures, "turning gestures back on persists in display settings");
            padModel.Page = 6; Pump();
            Descendants(padWindow).OfType<Button>().Single(b => Equals(b.Content, "预览启动参数")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(padModel.Details.Contains("usb-weims-trackpad,id=trackpad,bus=xhci.0,port=8"), "the UI preview includes a dedicated trackpad");
            padWindow.Close();
            Text.Chinese = false;
            app.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri("/Weims.Manager;component/Strings/en.xaml", UriKind.Relative) };
            var enModel = new MainViewModel(Path.Combine(fixture,"english-preferences"), null);
            Check(enModel.Page == 5, "first launch opens one-click runtime setup");
            enModel.Add(config.ConfigPath); enModel.CanEdit = true;
            var english = new MainWindow(enModel, detectOnLoad: false); english.Show(); Pump();
            Check(english.Title == "Weims · Virtual Machine Manager", "English window title");
            // The overview's monitor: dashes, and why, while the VM does not run; figures, units and bars from a reading.
            enModel.Page = 0; Pump();
            Check(enModel.Monitor is { Cpu: "—", Gpu: "—", Memory: "—", Frames: "—" } && ((TextBlock)english.FindName("MonitorNote")).Text.Contains("While the VM runs") && ((FrameworkElement)english.FindName("MonitorPanel")).IsVisible, "the overview's monitor says what it shows while the VM does not run");
            var sample = new VmReading(24.4, 38.2, (long)(8.2 * 1024 * 1024 * 1024), 32L << 30, 59.6)
            {
                ActiveProcessors = 8,
                Diagnostics = VmDiagnostics.Describe("display 0 refreshes at 119.88 Hz, which the guest chose")
            };
            enModel.Monitor.Show(sample, true); Pump();
            var frameLabel = (TextBlock)english.FindName("FramesFigure");
            Check(((TextBlock)english.FindName("CpuFigure")).ToolTip is "8 active vCPUs", "CPU tooltip uses the measured vCPU count");
            Check(frameLabel.ToolTip is string details && details.Contains("119.88 Hz") && frameLabel.Text.Contains("60"),
                "FPS and the display refresh tooltip are separate");
            enModel.Monitor.Show(null, false); Pump();
            Check(frameLabel.ToolTip == null, "previous VM's display measurements are cleared");
            enModel.Monitor.Show(sample, true); Pump();
            Check(enModel.Monitor is { Cpu: "24", CpuUnit: "%", Gpu: "38", GpuUnit: "%", Memory: "8.2", MemoryUnit: " / 32 GiB", Frames: "60", FramesUnit: " FPS" } && Math.Abs(enModel.Monitor.MemoryLevel - 25.625) < 0.01 && Math.Abs(enModel.Monitor.FramesLevel - 59.6 / 60 * 100) < 0.01 && enModel.Monitor.Note.Contains("Task Manager"), "a reading shows as figures, units and bars");
            Check(((TextBlock)english.FindName("CpuFigure")).Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text).SequenceEqual(new[] { "24", "%" }), "the CPU tile shows the reading");
            Shot(english, Path.Combine(output, "en-monitor.png"));
            enModel.Monitor.Show(new VmReading(10, null, 1L << 30, 32L << 30, null), false); Pump();
            Check(enModel.Monitor is { Gpu: "—", GpuLevel: 0, Frames: "—", FramesUnit: "" } && enModel.Monitor.Note.Contains("runtime update"), "without GPU counters or a runtime that counts frames, those tiles show a dash and the note says why");
            enModel.Monitor.Show(sample, true); Pump();
            Check(((ComboBox)english.FindName("LanguagePicker")).SelectedIndex == 1, "English is selected by default");
            for (int i = 0; i < 7; i++) { enModel.Page = i; Pump(); Shot(english, Path.Combine(output, $"en-page-{i}.png")); }
            enModel.Page = 5; english.Width = 960; english.Height = 660; Pump(); Shot(english, Path.Combine(output,"en-runtime-minimum.png"));
            Check(Descendants(english).OfType<Button>().Any(b => Equals(b.Content,"One-click setup")), "English automatic setup action is present");
            Check(!((Button)english.FindName("CancelSetup")).IsEnabled, "cancel setup disabled while idle");
            english.ShowEnvironment(new EnvironmentReport(true, true, true, true, true, "fixture", true)); Pump();
            Check(((TextBlock)english.FindName("RuntimeState")).Text == "Update available" && ((TextBlock)english.FindName("RuntimeHeadline")).Text == "A newer runtime is available" && ((TextBlock)english.FindName("RuntimeNextStep")).Text.Contains("One-click setup") && enModel.Message.Contains("newer runtime"), "outdated runtime is announced with the action that replaces it");
            Shot(english, Path.Combine(output, "en-runtime-outdated.png"));
            var banner = (Border)english.FindName("RuntimeBanner");
            Check(banner.Visibility == Visibility.Visible && ((TextBlock)english.FindName("RuntimeBannerTitle")).Text == "A newer runtime is available", "outdated runtime shows a banner");
            enModel.Page = 0; Pump();
            Check(banner.IsVisible && Equals(((Button)english.FindName("RuntimeBannerButton")).Content, "Update runtime now"), "the banner and its action show on other pages too");
            english.ShowEnvironment(new EnvironmentReport(true, true, true, true, true, "fixture", true, true)); Pump();
            Check(((TextBlock)english.FindName("RuntimeBannerTitle")).Text == "The runtime must be updated" && ((TextBlock)english.FindName("RuntimeBannerText")).Text.Contains("cannot start") && enModel.Message.Contains("cannot start"), "a required runtime update says that VMs cannot start");
            Shot(english, Path.Combine(output, "en-runtime-required-banner.png"));
            enModel.Page = 5; Pump();
            Check(((TextBlock)english.FindName("RuntimeHeadline")).Text == "The runtime must be updated", "the runtime page says the update is required");
            english.ShowEnvironment(new EnvironmentReport(true, true, true, false, true, "fixture", true, true)); Pump();
            Check(banner.IsVisible && ((TextBlock)english.FindName("RuntimeHeadline")).Text == "The runtime must be updated" && ((TextBlock)english.FindName("RuntimeState")).Text == "Update available", "a required update shows also when the old runtime no longer passes its check");
            Shot(english, Path.Combine(output, "en-runtime-required.png"));
            english.ShowEnvironment(new EnvironmentReport(true, true, true, true, true, "fixture")); Pump();
            Check(banner.Visibility == Visibility.Collapsed, "the banner goes once the runtime is current");
            Check(((TextBlock)english.FindName("RuntimeState")).Text == "Ready" && ((TextBlock)english.FindName("RuntimeHeadline")).Text == "Ready for your macOS VM", "current runtime shows as ready");
            var advancedRuntime = (Expander)english.FindName("AdvancedRuntime");
            Check(!advancedRuntime.IsExpanded && !((TextBox)english.FindName("QemuPath")).IsVisible, "manual runtime paths hidden by default");
            advancedRuntime.IsExpanded = true; Pump();
            Check(((TextBox)english.FindName("QemuPath")).IsVisible, "custom paths remain available in advanced settings");
            advancedRuntime.IsExpanded = false; Pump();

            enModel.Selected!.SshPortInput = "unsaved-invalid-port";
            var language = (ComboBox)english.FindName("LanguagePicker"); language.SelectedIndex = 0; Pump();
            Check(File.ReadAllText(Path.Combine(enModel.DataDirectory,"language.txt")) == "zh-CN", "language choice persisted");
            Check(english.Title != "Weims · Virtual Machine Manager", "language switches current window title immediately");
            Check(enModel.Page == 5 && enModel.Selected!.Resolution == "2560x1440", "language switch preserves current page and VM configuration");

            Shot(english, Path.Combine(output,"zh-runtime-simple.png"));
            Check(enModel.Selected!.SshPortInput == "unsaved-invalid-port", "language change preserves unsaved invalid field text");
            var theme = (System.Windows.Controls.Primitives.Selector)english.FindName("ThemePicker");
            Check(Equals(theme.SelectedValue, "light") && ((ComboBox)theme).Items.Cast<ComboBoxItem>().Select(i => (string)i.Tag).SequenceEqual(App.Themes), "Light is the default, of the five appearances the picker offers");
            var stage = (Grid)english.FindName("Stage"); var pictureButton = (Button)english.FindName("PictureButton");
            Color BrushColor(Brush brush) => ((SolidColorBrush)brush).Color;
            Check(Backdrop.Frosted == null && Descendants(english).OfType<GlassPanel>().Count() >= 4 && stage.Background is SolidColorBrush { Color: var lightCanvas } && lightCanvas == Color.FromRgb(0xF8,0xF8,0xF8) && BrushColor((Brush)app.FindResource("Card")) == Colors.White && BrushColor((Brush)app.FindResource("Accent")) == Color.FromRgb(0x00,0x5F,0xB8), "Light keeps the panels, plain, in VS Code's light colours, with no picture");
            string IconName(Window w) => w.Icon is System.Windows.Media.Imaging.BitmapFrame { Decoder: System.Windows.Media.Imaging.IconBitmapDecoder { Frames.Count: > 4 } } frame ? Path.GetFileName(frame.ToString()) : "";
            Check(IconName(english) == "weims-vscode-light.ico" && !app.IsDark && app.IconFile == ShortcutIcons.VsCodeLightIconFile, "Light gives the window the icon in VS Code's light colours, all sizes of it");
            Check(pictureButton.Visibility == Visibility.Collapsed, "the picture button is there only with a custom picture");
            theme.SelectedValue = "snow"; Pump();
            Check(stage.Background is ImageBrush { ImageSource: BitmapImage { UriSource: var snow } } && snow.OriginalString.EndsWith("snow.jpg") && Backdrop.Frosted != null && !app.IsDark && IconName(english) == "weims.ico", "Snow lays frosted panels over the snow picture, with the light icon");
            theme.SelectedValue = "shadow"; Pump();
            Check(stage.Background is ImageBrush { ImageSource: BitmapImage { UriSource: var shadow } } && shadow.OriginalString.EndsWith("shadow.jpg") && Backdrop.Frosted != null && app.IsDark && IconName(english) == "weims-dark.ico", "Shadow is the shadow picture, frosted, with the dark icon");
            Check(CustomBackground.Brightness(new BitmapImage(new Uri("pack://application:,,,/Weims.Manager;component/Assets/snow.jpg"))) > 0.5 && CustomBackground.Brightness(new BitmapImage(new Uri("pack://application:,,,/Weims.Manager;component/Assets/shadow.jpg"))) < 0.5, "the brightness test reads the snow picture as light and the shadow picture as dark");
            // A custom picture: refused where it is not one, kept as a copy, its glass chosen by its brightness.
            string Picture(string name, Color color, int width = 64, int height = 48)
            {
                var pixels = new byte[width * height * 4];
                for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = color.B; pixels[i + 1] = color.G; pixels[i + 2] = color.R; pixels[i + 3] = 255; }
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
                var file = Path.Combine(output, name); using (var stream = File.Create(file)) encoder.Save(stream); return file;
            }
            var notPicture = Path.Combine(output, "not-a-picture.png"); File.WriteAllText(notPicture, "not a picture");
            bool refused = false; try { CustomBackground.Import(notPicture, enModel.DataDirectory); } catch (InvalidDataException) { refused = true; }
            Check(refused && !File.Exists(CustomBackground.PathIn(enModel.DataDirectory)), "a file that is not a picture is refused and nothing is kept");
            var darkPicture = Picture("dark-picture.png", Color.FromRgb(0x20, 0x22, 0x30));
            CustomBackground.Import(darkPicture, enModel.DataDirectory); File.Delete(darkPicture);
            theme.SelectedValue = "custom"; Pump();
            Check(app.Theme == "custom" && app.IsDark && stage.Background is ImageBrush { ImageSource: BitmapSource { PixelWidth: 64 } } && Backdrop.Frosted != null && IconName(english) == "weims-dark.ico" && BrushColor((Brush)app.FindResource("Base")) == Color.FromRgb(0x21,0x1E,0x2D), "a dark custom picture, kept after its file is gone, gets Shadow's glass and the dark icon");
            Check(File.ReadAllText(Path.Combine(enModel.DataDirectory, App.ThemeFile)) == "custom" && pictureButton.Visibility == Visibility.Visible, "the custom appearance is saved and shows the picture button");
            Shot(english, Path.Combine(output, "custom-dark-picture.png"));
            CustomBackground.Import(Picture("light-picture.png", Color.FromRgb(0xE8, 0xEE, 0xF6)), enModel.DataDirectory); app.ApplyTheme("custom"); Pump();
            Check(!app.IsDark && IconName(english) == "weims.ico" && BrushColor((Brush)app.FindResource("Base")) == Color.FromRgb(0xEF,0xF1,0xF8) && stage.Background is ImageBrush { ImageSource: BitmapSource { PixelWidth: 64 } }, "a light custom picture gets Snow's glass and the light icon");
            Check(CustomBackground.Decode(File.ReadAllBytes(Picture("wide-picture.png", Colors.Gray, 4000, 10)), "wide").Image.PixelWidth == CustomBackground.MaxSide, "a picture wider than the limit is shown smaller");
            File.WriteAllText(CustomBackground.PathIn(enModel.DataDirectory), "broken"); app.LoadTheme(enModel.DataDirectory); Pump();
            Check(app.Theme == "light" && Backdrop.Frosted == null, "a saved picture that cannot be read falls back to Light");
            File.Delete(CustomBackground.PathIn(enModel.DataDirectory));
            theme.SelectedValue = "dark"; Pump();
            Check(IconName(english) == "weims-vscode-dark.ico" && app.IsDark && app.IconFile == ShortcutIcons.VsCodeDarkIconFile && Backdrop.Frosted == null && stage.Background is SolidColorBrush, "Dark gives the open window the icon in VS Code's dark colours, with no picture");
            Check(BrushColor(english.Background) == Color.FromRgb(0x18,0x18,0x18) && BrushColor((Brush)app.FindResource("Card")) == Color.FromRgb(0x1F,0x1F,0x1F) && BrushColor((Brush)app.FindResource("Accent")) == Color.FromRgb(0x00,0x78,0xD4), "Dark is VS Code's dark colours, applied to the existing window immediately");
            Check(File.ReadAllText(Path.Combine(enModel.DataDirectory, App.ThemeFile)) == "dark" && pictureButton.Visibility == Visibility.Collapsed, "appearance selection saved");
            Check(enModel.Page == 5 && enModel.Selected!.SshPortInput == "unsaved-invalid-port", "theme switch preserves current page and unsaved edits");
            Check(ReferenceEquals(english.DataContext, enModel), "theme switch keeps existing view model");
            var themeBottom = theme.TranslatePoint(new Point(0, theme.ActualHeight), english);
            var navigation = (ListBox)english.FindName("Navigation");
            var navigationBottom = navigation.TranslatePoint(new Point(0, navigation.ActualHeight), english);
            var languageTop = language.TranslatePoint(new Point(0, 0), english);
            Check(themeBottom.Y < english.ActualHeight && navigationBottom.Y < languageTop.Y, "appearance and navigation fit minimum window height");
            language.SelectedIndex = 1; Pump();
            Check(app.Theme == "dark" && BrushColor(english.Background) == Color.FromRgb(0x18,0x18,0x18), "language switch does not reset dark appearance");
            Check(Equals(((ComboBox)theme).SelectionBoxItem, "Dark"), "the appearance picker shows its choice in the new language");
            for (int i=0;i<7;i++) { enModel.Page=i; Pump(); Shot(english,Path.Combine(output,$"dark-page-{i}.png")); }
            enModel.Page=2; Pump();
            Check(Descendants(english).OfType<TextBlock>().Any(t=>t.Text=="GUEST TOOLS") && Equals(((CheckBox)english.FindName("IntegrationEnabled")).Content,"Enable Guest Tools integration for this VM") && Equals(((Button)english.FindName("PairButton")).Content,"Pair Guest Tools…"), "Guest Tools section is present in English");
            Broker("0427"); _ = enModel.Refresh();
            var darkDigits=(TextBlock)english.FindName("PairingDigits");
            Check(Until(()=>darkDigits.Text=="0427") && Equals(((Button)english.FindName("ConfirmPairingButton")).Content,"They match — pair") && Equals(((Button)english.FindName("DeclinePairingButton")).Content,"They differ") && ((TextBlock)english.FindName("PairingPrompt")).Text.Contains("macOS user hoyer asks to pair"), "the number comparison is presented in English");
            ((FrameworkElement)((StackPanel)english.FindName("PairingPanel")).Children[3]).BringIntoView(); Pump(); Shot(english,Path.Combine(output,"guest-tools-en-dark.png"));
            Check(BrushColor(darkDigits.Foreground)==BrushColor((Brush)app.FindResource("Ink")), "the pairing number is readable in the dark appearance");
            File.Delete(Integration.StatePath(config)); _ = enModel.Refresh(); Until(()=>((StackPanel)english.FindName("PairingPanel")).Visibility==Visibility.Collapsed);
            var darkResolution=(ComboBox)english.FindName("Resolution");
            var editor=(TextBox)darkResolution.Template.FindName("PART_EditableTextBox",darkResolution);
            editor.SetCurrentValue(TextBox.TextProperty,"2560x1600"); Pump();
            Check(enModel.Selected!.Resolution=="2560x1600", "themed editable resolution still updates configuration");
            Check(BrushColor(editor.Foreground)==BrushColor((Brush)app.FindResource("Ink")), "editable combo uses readable dark foreground");
            darkResolution.IsDropDownOpen=true; Pump();
            var popup=(System.Windows.Controls.Primitives.Popup)darkResolution.Template.FindName("PART_Popup",darkResolution);
            Check(BrushColor(((Border)popup.Child).Background)==BrushColor((Brush)app.FindResource("PopupFill")) && BrushColor(((Border)popup.Child).Background).A==255, "dropdown popup uses an opaque dark surface");
            var resolutionItem=(ComboBoxItem)darkResolution.ItemContainerGenerator.ContainerFromIndex(0);
            resolutionItem.IsSelected=true; darkResolution.IsDropDownOpen=false; Pump();
            Check(enModel.Selected.Resolution=="1280x800", "themed dropdown selection still updates editable configuration");
            var darkWizard=new RecoveryWindow(enModel.Engine,null) {Owner=english}; darkWizard.Show(); Pump();
            Check(BrushColor(darkWizard.Background)==BrushColor(english.Background), "new recovery window uses selected theme");
            Check(IconName(darkWizard)=="weims-vscode-dark.ico", "a new window takes the Dark icon too");
            // Shortcuts: only one that starts this exe changes, to an icon file beside the exe and back to the exe's own icon.
            var linkHome = Directory.CreateTempSubdirectory("weims-shortcuts-").FullName;
            try
            {
                var fakeExe = Path.Combine(linkHome, "Weims.Manager.exe"); File.WriteAllBytes(fakeExe, []);
                var otherExe = Path.Combine(linkHome, "Other.exe"); File.WriteAllBytes(otherExe, []);
                var ours = Path.Combine(linkHome, "Weims Manager.lnk"); var theirs = Path.Combine(linkHome, "Other.lnk");
                ShortcutIcons.Create(ours, fakeExe); ShortcutIcons.Create(theirs, otherExe);
                Check(ShortcutIcons.Sync(fakeExe, ShortcutIcons.DarkIconFile, [ours, theirs]) == 0 && ShortcutIcons.IconOf(ours).Path == fakeExe, "without weims-dark.ico beside the exe no shortcut changes");
                File.Copy(Path.Combine(AppContext.BaseDirectory, ShortcutIcons.DarkIconFile), Path.Combine(linkHome, ShortcutIcons.DarkIconFile));
                Check(ShortcutIcons.Sync(fakeExe, ShortcutIcons.DarkIconFile, [ours, theirs, Path.Combine(linkHome, "missing.lnk")]) == 1 && ShortcutIcons.IconOf(ours) == (Path.Combine(linkHome, ShortcutIcons.DarkIconFile), 0) && ShortcutIcons.IconOf(theirs).Path == otherExe, "dark: the app's shortcut takes weims-dark.ico, another program's shortcut is untouched");
                Check(ShortcutIcons.Sync(fakeExe, ShortcutIcons.DarkIconFile, [ours]) == 0, "a shortcut that already matches is not rewritten");
                foreach (var file in new[] { ShortcutIcons.VsCodeLightIconFile, ShortcutIcons.VsCodeDarkIconFile }) File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(linkHome, file));
                Check(ShortcutIcons.Sync(fakeExe, ShortcutIcons.VsCodeDarkIconFile, [ours]) == 1 && ShortcutIcons.IconOf(ours) == (Path.Combine(linkHome, ShortcutIcons.VsCodeDarkIconFile), 0) && ShortcutIcons.Sync(fakeExe, ShortcutIcons.VsCodeLightIconFile, [ours]) == 1 && ShortcutIcons.IconOf(ours) == (Path.Combine(linkHome, ShortcutIcons.VsCodeLightIconFile), 0), "Dark and Light put their VS Code icons beside the exe on the shortcut");
                Check(ShortcutIcons.Sync(fakeExe, ShortcutIcons.ExeIconFile, [ours, theirs]) == 1 && ShortcutIcons.IconOf(ours) == (fakeExe, 0), "Snow: the shortcut is back on the exe's own icon");
            }
            finally { Directory.Delete(linkHome, true); }
            Check(Descendants(darkWizard).OfType<Label>().All(l=>BrushColor(l.Foreground)==BrushColor((Brush)app.FindResource("Ink"))), "wizard labels use dark foreground");
            Check(Descendants(darkWizard).OfType<CheckBox>().All(c=>BrushColor(c.Foreground)==BrushColor((Brush)app.FindResource("Ink"))), "wizard switches use dark foreground");
            Shot(darkWizard,Path.Combine(output,"dark-recovery-wizard.png"));
            theme.SelectedValue="light"; Pump();
            Check(BrushColor(english.Background)==Color.FromRgb(0xF8,0xF8,0xF8) && BrushColor(darkWizard.Background)==BrushColor(english.Background), "switching back updates all open windows");
            Check(IconName(english)=="weims-vscode-light.ico" && IconName(darkWizard)=="weims-vscode-light.ico", "switching back gives all open windows the Light icon");
            darkWizard.Close();
            theme.SelectedValue="dark"; Pump(); app.ApplyTheme("light"); app.LoadTheme(enModel.DataDirectory); Pump();
            Check(app.Theme=="dark", "persisted dark preference reloads");
            theme.SelectedValue="light"; Pump();
            File.WriteAllText(Path.Combine(enModel.DataDirectory,App.ThemeFile),"unknown"); app.LoadTheme(enModel.DataDirectory);
            Check(app.Theme=="light", "unknown saved theme falls back to light");
            File.Delete(Path.Combine(enModel.DataDirectory,App.ThemeFile)); File.WriteAllText(Path.Combine(enModel.DataDirectory,"theme.txt"),"dark"); app.LoadTheme(enModel.DataDirectory);
            Check(app.Theme=="light" && !app.IsDark, "an appearance saved by 1.3.0 or before (theme.txt) is not read: everyone starts again on Light");
            File.Delete(Path.Combine(enModel.DataDirectory,"theme.txt"));
            language.SelectedIndex = 1; Pump();
            Check(english.Title == "Weims · Virtual Machine Manager", "switch back to English without reopening window");
            // Shut down now asks in a card of the Manager's own: its theme, its language, its rounded corners.
            ConfirmDialog Question() { var q = MainWindow.ShutdownNowQuestion; var d = new ConfirmDialog(q.Heading, q.Body, q.Confirm, q.Cancel) { Owner = english }; d.Show(); Pump(); return d; }
            var ask = Question(); var card = (Border)ask.FindName("Card");
            Check(BrushColor(card.Background) == BrushColor((Brush)app.FindResource("PopupFill")) && BrushColor(card.Background) == Color.FromRgb(0xF8,0xF8,0xF8) && card.CornerRadius.TopLeft >= 12 && ask.WindowStyle == WindowStyle.None && ask.AllowsTransparency, "shut-down-now question is a rounded card in the light theme");
            Check(Equals(((Button)ask.FindName("CancelButton")).Content, "Cancel") && Equals(((Button)ask.FindName("ConfirmButton")).Content, "Shut down now") && ((TextBlock)ask.FindName("Heading")).Text == "Shut macOS down now?", "shut-down-now question speaks the Manager's English");
            Check(FocusManager.GetFocusedElement(ask) == ask.FindName("CancelButton") && ((Button)ask.FindName("CancelButton")).IsCancel, "Cancel has the focus, and Esc cancels");
            Shot(ask, Path.Combine(output,"en-light-shutdown-now.png"));
            // The message boxes the Manager showed before are this card too: a notice has one button, which Enter and Esc press.
            var notice = new ConfirmDialog("Please check", "Correct the highlighted fields; ports must be integers.", "OK", null, ConfirmDialog.Kind.Notice) { Owner = english }; notice.Show(); Pump();
            Check(((Button)notice.FindName("CancelButton")).Visibility == Visibility.Collapsed && ((Button)notice.FindName("ConfirmButton")) is { IsDefault: true, IsCancel: true } && FocusManager.GetFocusedElement(notice) == notice.FindName("ConfirmButton"), "a notice is the same card with one button, which Enter and Esc press");
            Shot(notice, Path.Combine(output,"en-light-notice.png")); notice.Close();
            theme.SelectedValue="dark"; Pump();
            Check(BrushColor(card.Background) == BrushColor((Brush)app.FindResource("PopupFill")) && BrushColor(card.Background) == Color.FromRgb(0x20,0x20,0x20), "an open question follows the dark theme");
            ask.Close(); language.SelectedIndex = 0; Pump();
            ask = Question();
            Check(Equals(((Button)ask.FindName("CancelButton")).Content, "取消") && Equals(((Button)ask.FindName("ConfirmButton")).Content, "立即关机") && ((TextBlock)ask.FindName("Heading")).Text.Contains("立即关机"), "shut-down-now question speaks the Manager's Chinese");
            Shot(ask, Path.Combine(output,"zh-dark-shutdown-now.png")); ask.Close();
            theme.SelectedValue="light"; language.SelectedIndex = 1; Pump();
            enModel.Page = 7; Pump();
            Check(Descendants(english).OfType<Button>().Any(b => Equals(b.Content, "Check for updates")), "update page available in English");
            Check(!((Button)english.FindName("InstallUpdateButton")).IsEnabled, "install is disabled without a newer verified release");
            {
                var olderPicker = (ComboBox)english.FindName("OlderPicker"); var installOlder = (Button)english.FindName("InstallOlderButton");
                Check(!olderPicker.IsEnabled && !installOlder.IsEnabled && Descendants(english).OfType<Button>().Any(b => Equals(b.Content, "List earlier versions")), "earlier versions are listed only when asked");
                ManagerRelease Older(string tag) => new(tag, ReleaseVersion.Parse(tag), "", $"Weims-Manager-{tag.TrimStart('v')}-Setup-x64.exe", "https://github.com/", 1, new string('0', 64));
                english.ShowOlder([Older("v1.3.1"), Older("v1.2.3-pre.1")]); Pump();
                Check(olderPicker.IsEnabled && installOlder.IsEnabled && olderPicker.SelectedIndex == 0 && Equals(olderPicker.Items[0], "1.3.1") && Equals(olderPicker.Items[1], "1.2.3-pre.1 (preview)"), "earlier versions are offered newest first, previews marked");
                english.ShowOlder([]); Pump();
                Check(!olderPicker.IsEnabled && !installOlder.IsEnabled && ((TextBlock)english.FindName("OlderStatus")).Text.Contains("no earlier version"), "without an earlier version nothing can be installed, and it says so");
            }
            var channel = (ComboBox)english.FindName("ChannelPicker"); string own = ReleaseVersion.Parse(MainWindow.VersionNumber).Preview == null ? "stable" : "preview", other = own == "stable" ? "preview" : "stable";
            Check((string)channel.SelectedValue == own, "update channel starts as the installed build's own");
            string before = ((TextBlock)english.FindName("UpdateChannel")).Text;
            channel.SelectedValue = other; Pump();
            Check(File.ReadAllText(Path.Combine(enModel.DataDirectory, "update-channel.txt")) == other && ((TextBlock)english.FindName("UpdateChannel")).Text != before, "update channel choice saved and explained");
            channel.SelectedValue = own; Pump();
            Check(ReleaseChannel.Read(enModel.DataDirectory, MainWindow.VersionNumber) == own, "update channel can be switched back");
            var autoCheck = (CheckBox)english.FindName("AutoUpdateCheck");
            Check(autoCheck.IsChecked == true && Equals(autoCheck.Content, "Check for updates automatically"), "automatic update checks start on");
            autoCheck.IsChecked = false; autoCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
            Check(File.ReadAllText(Path.Combine(enModel.DataDirectory, "update-check.txt")) == "off" && !AutomaticUpdateCheck.Enabled(enModel.DataDirectory), "turning automatic update checks off is saved");
            autoCheck.IsChecked = true; autoCheck.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
            Check(AutomaticUpdateCheck.Enabled(enModel.DataDirectory), "turning automatic update checks on again is saved");
            // What an automatic check found is pointed out by a red dot beside Software updates, until that page shows it.
            enModel.Page = 0; Pump();
            var dot = (System.Windows.Shapes.Ellipse)english.FindName("UpdateDot");
            Check(dot.Visibility != Visibility.Visible, "no red dot while no newer version was found");
            ManagerRelease Found(string tag) => new(tag, ReleaseVersion.Parse(tag), "Notes", $"Weims-Manager-{tag.TrimStart('v')}-Setup-x64.exe", $"https://github.com/{ManagerUpdates.Repository}/releases/download/{tag}/Weims-Manager-{tag.TrimStart('v')}-Setup-x64.exe", 4, new string('0', 64));
            english.UpdateFound(Found("v99.0.0")); Pump();
            Check(dot.Visibility == Visibility.Visible && BrushColor(dot.Fill) == BrushColor((Brush)app.FindResource("Badge")), "an update found by the automatic check puts a red dot beside Software updates");
            Shot(english, Path.Combine(output, "en-update-dot.png"));
            theme.SelectedValue = "dark"; language.SelectedIndex = 0; Pump();
            Check(dot.Visibility == Visibility.Visible, "the red dot stays through a change of theme and language");
            Shot(english, Path.Combine(output, "zh-dark-update-dot.png"));
            theme.SelectedValue = "light"; language.SelectedIndex = 1; Pump();
            enModel.Page = 7; Pump();
            Check(dot.Visibility != Visibility.Visible && File.ReadAllText(Path.Combine(enModel.DataDirectory, "update-notice.txt")) == "v99.0.0", "opening Software updates takes the dot away and remembers the version");
            enModel.Page = 0; english.UpdateFound(Found("v99.0.0")); Pump();
            Check(dot.Visibility != Visibility.Visible, "a version already shown brings no dot back");
            english.UpdateFound(Found("v99.1.0")); Pump();
            Check(dot.Visibility == Visibility.Visible, "a later version brings the dot back");
            // A change of channel drops what was found, and the dot with it.
            channel.SelectedValue = other; Pump(); channel.SelectedValue = own; Pump();
            Check(dot.Visibility != Visibility.Visible && !((Button)english.FindName("InstallUpdateButton")).IsEnabled, "what was found goes with a change of channel, the dot too");
            enModel.Page = 7; Pump();
            language.SelectedIndex = 0; Pump();
            Check(((TextBlock)english.FindName("UpdateChannel")).Text.Contains("正式版"), "update channel text switches language");
            Shot(english, Path.Combine(output,"zh-updates.png"));
            language.SelectedIndex = 1; Pump();
            Check(((TextBox)english.FindName("ReleaseNotes")).Text.Contains("\n"), "bundled update notes preserve readable paragraphs");
            Shot(english, Path.Combine(output,"en-updates.png"));
            // Japanese: the whole window, the texts made in code, the dialog and the wizard, as for the other two.
            var jaTable = new ResourceDictionary { Source = new Uri("/Weims.Manager;component/Strings/ja.xaml", UriKind.Relative) };
            var enTable = new ResourceDictionary { Source = new Uri("/Weims.Manager;component/Strings/en.xaml", UriKind.Relative) };
            static IEnumerable<string> Keys(ResourceDictionary table) => table.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k, StringComparer.Ordinal);
            Check(Keys(jaTable).SequenceEqual(Keys(enTable)) && jaTable.Values.Cast<object>().All(v => v is string s && s.Trim().Length > 0), "the Japanese table has every key of the English one, none empty");
            language.SelectedIndex = 2; Pump();
            Check(File.ReadAllText(Path.Combine(enModel.DataDirectory, "language.txt")) == "ja" && Text.Current == Language.Japanese && enModel.Message == "日本語に切り替えました。", "Japanese is chosen, saved and confirmed in Japanese");
            Check(english.Title == (string)jaTable["S0"] && english.Title.StartsWith("Weims · ") && english.Title != "Weims · Virtual Machine Manager", "the window title is Japanese");
            Check(Descendants(english).OfType<Button>().Any(b => Equals(b.Content, jaTable["UpdateCheck"])), "the Updates page is Japanese");
            string channelText = ((TextBlock)english.FindName("UpdateChannel")).Text;
            Check(channelText.Length > 0 && !channelText.Contains("stable") && !channelText.Contains("正式版。"), "texts made in code are Japanese");
            for (int i = 0; i < 7; i++) { enModel.Page = i; Pump(); Shot(english, Path.Combine(output, $"ja-page-{i}.png")); }
            var jaSize = (english.Width, english.Height); english.Width = 960; english.Height = 660; Pump();
            Check(navigation.TranslatePoint(new Point(0, navigation.ActualHeight), english).Y < language.TranslatePoint(new Point(0, 0), english).Y, "the Japanese navigation fits the minimum window height");
            english.Width = jaSize.Width; english.Height = jaSize.Height; Pump();
            theme.SelectedValue = "dark"; Pump();
            for (int i = 0; i < 7; i++) { enModel.Page = i; Pump(); Shot(english, Path.Combine(output, $"ja-dark-page-{i}.png")); }
            enModel.Page = 0; english.UpdateFound(Found("v99.2.0")); Pump();
            Check(dot.Visibility == Visibility.Visible, "the red dot is shown in Japanese too");
            Shot(english, Path.Combine(output, "ja-dark-update-dot.png"));
            ask = Question();
            string jaCancel = (string)((Button)ask.FindName("CancelButton")).Content, jaHeading = ((TextBlock)ask.FindName("Heading")).Text;
            Check(jaCancel is not ("Cancel" or "取消") && jaHeading != "Shut macOS down now?" && !jaHeading.Contains("立即"), "shut-down-now question speaks the Manager's Japanese");
            Shot(ask, Path.Combine(output, "ja-dark-shutdown-now.png")); ask.Close();
            var jaWizard = new RecoveryWindow(enModel.Engine, null) { Owner = english }; jaWizard.Show(); Pump();
            Check(jaWizard.Title is not ("Weims · Recovery Setup" or "") && !jaWizard.Title.Contains("恢复"), "the recovery wizard is Japanese");
            Shot(jaWizard, Path.Combine(output, "ja-recovery-wizard.png")); jaWizard.Close();
            enModel.Page = 7; Pump();
            theme.SelectedValue = "light"; language.SelectedIndex = 1; Pump();
            Check(Text.Current == Language.English && english.Title == "Weims · Virtual Machine Manager", "back to English from Japanese");
            var englishWizard = new RecoveryWindow(enModel.Engine, null) { Owner = english }; englishWizard.Show(); Pump();
            Check(((CheckBox)englishWizard.FindName("DownloadRecovery")).IsChecked == true, "Apple recovery download enabled by default");
            Check(((CheckBox)englishWizard.FindName("ManualBoot")).IsChecked != true, "manual boot preparation disabled by default");
            Check(Descendants(englishWizard).OfType<Expander>().All(e => !e.IsExpanded), "advanced boot fields collapsed");
            Check(englishWizard.Title == "Weims · Intel recovery", "English recovery wizard title");
            Shot(englishWizard, Path.Combine(output,"en-recovery-wizard.png")); englishWizard.Close();

            // Capture the same eight pages and both creation paths under every
            // localization and theme without enumerating host hardware.
            english.Close();
            english = new MainWindow(enModel, detectOnLoad: false);
            if (Environment.GetEnvironmentVariable("WEIMS_TEST_DISPLAY") is { } monitorNumber)
                Check(WindowPlacement.Place(english, monitorNumber) && !english.ShowActivated, "place Manager before showing it");
            english.Show(); Pump();
            language = (ComboBox)english.FindName("LanguagePicker");
            theme = (System.Windows.Controls.Primitives.Selector)english.FindName("ThemePicker");
            Check(!WindowPlacement.Place(english, "missing"), "unavailable displays never fall back to the main screen");
            var intel = enModel.Selected!;
            intel.SshPortInput = "2222";
            var armFolder = Directory.CreateDirectory(Path.Combine(fixture, "ARM27")).FullName;
            var armConfig = Arm64Machines.Project(new Arm64Control.Guest("macOS-27", armFolder, "stopped")
            {
                Arm64 = new(4, 8192, Touch("arm27.qcow2"), Path.Combine(armFolder, "qmp.sock"),
                    true, false, null, true, false, "1920x1080", false)
            });
            enModel.Machines.Add(armConfig);
            enModel.SaveLibrary();
            Check(!File.ReadAllText(Path.Combine(enModel.DataDirectory, "library.json")).Contains(".weims-arm64")
                && !File.Exists(armConfig.ConfigPath), "ARM64 and Intel registries stay independent");
            Touch("qemu-system-aarch64.exe"); Touch("reims-ctl.exe");
            var cpuLimit = (ComboBox)english.FindName("RootstockLimit");
            enModel.Page = 1; enModel.Selected = armConfig; Pump();
            enModel.CanEdit = true; Pump();
            Check(cpuLimit.IsVisible && cpuLimit.IsEnabled && Equals(cpuLimit.SelectedItem, 8)
                && cpuLimit.Items.Cast<int>().SequenceEqual([8, 12, 16]), "a legacy ARM64 VM keeps the default Rootstock limit");
            foreach (int cap in new[] { 12, 16, 8 })
            {
                cpuLimit.SetCurrentValue(ComboBox.SelectedItemProperty, cap); Pump();
                Check(armConfig.RootstockCpuLimit == cap && armConfig.Cpus == 4, "the Rootstock limit leaves requested vCPUs unchanged");
                var mode = english.FindResource(cap == 8 ? "ArmDefault" : "ArmExperimental");
                Check(Descendants(cpuLimit).OfType<TextBlock>().Any(block => Equals(block.Text, mode)),
                    "the selected Rootstock policy shows its default or experimental label");
                enModel.Selected = intel; Pump();
                Check(!cpuLimit.IsVisible && !cpuLimit.IsEnabled && enModel.SelectedArm == null
                    && !intel.Data.ContainsKey("rootstock_cpu_limit"), "switching to Intel disconnects the Rootstock setting");
                enModel.Selected = armConfig; Pump();
                Check(Equals(cpuLimit.SelectedItem, cap), "switching back restores the ARM64 limit");
            }
            enModel.Busy = true; Pump();
            Check(!cpuLimit.IsEnabled, "the Rootstock limit is read-only during an operation");
            enModel.Busy = false;
            foreach (var (locale, index) in new[] { ("zh", 0), ("en", 1), ("ja", 2) })
            foreach (var paint in new[] { "light", "dark" })
            {
                language.SelectedIndex = index; theme.SelectedValue = paint; Pump();
                var stem = $"{locale}-{paint}";
                foreach (var machine in new[] { intel, armConfig })
                {
                    var beforeCpus = machine.Cpus;
                    var beforeMemory = machine.MemoryMiB;
                    enModel.Selected = machine; Pump();
                    enModel.CanEdit = true;
                    var cpuOptions = ((ComboBox)english.FindName("Cpus")).Items.Cast<int>().ToArray();
                    Check(cpuOptions.Max() == (machine.IsArm64 ? 16 : 64) && cpuOptions.Contains(machine.Cpus)
                        && machine.Cpus == beforeCpus, stem + " " + machine.Architecture + " CPU choices match the controller");
                    var presets = ((ComboBox)english.FindName("Memory")).Items.Cast<int>().ToArray();
                    Check(presets.Max() == (machine.IsArm64 ? 192512 : 262144) && machine.MemoryMiB == beforeMemory,
                        stem + " " + machine.Architecture + " memory presets preserve the current VM");
                    Check(((TextBlock)english.FindName("PlatformText")).Text == (machine.IsArm64 ? "Windows · ARM64" : "Windows · WHPX"),
                        stem + " selected VM determines the platform");
                    english.ShowUsb([stick, uasDisk, camera], [], false);
                    Pump();
                    Check(english.UsbRows.First(x => x.Device.InstanceId == stick.InstanceId).UsbOnly == machine.IsArm64,
                        stem + " USB modes depend on architecture");
                    foreach (var id in new[] { "ModelSettings", "RecoverySettings", "IntelBootNote", "IntelRecoveryHelp", "ArmSound", "ArmLimits" })
                        Check((((FrameworkElement)english.FindName(id)).Visibility == Visibility.Visible)
                            == (id is "ArmSound" or "ArmLimits" ? machine.IsArm64 : machine.IsIntel), stem + " " + machine.Architecture + " " + id);
                    for (int page = 0; page < 8; page++)
                    {
                        enModel.Page = page; Pump();
                        if (page == 3 && machine.IsIntel)
                        {
                            var picker = Descendants(english).OfType<ComboBox>().First(box => box.DataContext is UsbRow && box.IsVisible);
                            var first = (ComboBoxItem)picker.Items[0];
                            Check(Equals(first.Content, Text.Get("作为磁盘", "As a disk", "ディスクとして")) && picker.SelectedIndex == 0,
                                stem + " USB mode follows the active language and keeps the selection");
                        }
                        var body = Descendants(english).OfType<ScrollViewer>().Where(v => v.IsVisible && v.ActualWidth > 520)
                            .OrderByDescending(v => v.ActualHeight).FirstOrDefault();
                        body?.ScrollToTop(); Pump();
                        Shot(english, Path.Combine(output, $"{stem}-{machine.Architecture}-{page}.png"));
                        if (body is { ScrollableHeight: > 0 } && page is 0 or 1 or 2 or 3 or 4 or 7)
                        {
                            int section = 0;
                            for (double y = 0; y < body.ScrollableHeight; )
                            {
                                y = Math.Min(body.ScrollableHeight, y + body.ViewportHeight * 0.91);
                                body.ScrollToVerticalOffset(y); Pump();
                                Shot(english, Path.Combine(output, $"{stem}-{machine.Architecture}-{page}-scroll{++section}.png"));
                            }
                            body.ScrollToTop(); Pump();
                        }
                    }
                }
                var recover = new RecoveryWindow(enModel.Engine, null) { Owner = english };
                recover.Show(); Pump();
                var versions = (ComboBox)recover.FindName("VersionPicker");
                Check(versions.Items.Count == 6 && versions.SelectedIndex == 0, stem + " Intel versions default to Tahoe");
                Shot(recover, Path.Combine(output, $"{stem}-Intel-wizard.png"));
                Descendants(recover).OfType<ScrollViewer>().First(v => v.ActualWidth > 520).ScrollToBottom(); Pump();
                Shot(recover, Path.Combine(output, $"{stem}-Intel-wizard-scroll1.png"));
                versions.SelectedIndex = 5; Pump();
                Check(((TextBox)recover.FindName("VmName")).Text == "macOS-BigSur", stem + " version updates default name");
                ((TextBox)recover.FindName("VmName")).Text = "my-own-name";
                versions.SelectedIndex = 1; Pump();
                Check(((TextBox)recover.FindName("VmName")).Text == "my-own-name", stem + " custom name retained");
                recover.Close();
                var armWizard = new Arm64Window(fixture, fixture) { Owner = english };
                armWizard.Show(); Pump();
                Shot(armWizard, Path.Combine(output, $"{stem}-ARM64-wizard.png"));
                Descendants(armWizard).OfType<ScrollViewer>().First(v => v.ActualWidth > 520).ScrollToBottom(); Pump();
                Shot(armWizard, Path.Combine(output, $"{stem}-ARM64-wizard-scroll1.png"));
                armWizard.Close();
            }
            english.Close();
            File.WriteAllText(Path.Combine(output,"result.txt"),$"{checks} WPF UI contract checks passed. Three languages, five appearances, seven pages, minimum window and recovery wizard rendered.");
            Console.WriteLine($"{checks} WPF UI checks passed."); app.Shutdown(); return 0;
        }
        catch(Exception e) { File.WriteAllText(Path.Combine(output,"error.txt"),e.ToString()); Console.Error.WriteLine(e); app.Shutdown(); return 1; }
    }
    // Construct the real localized dialogs without opening windows or running a controller.
    static int Arm64Check()
    {
        var app = new App { CreateStartupWindow = false, ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        string fixture = Path.Combine(Path.GetTempPath(), "weims-arm64-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        int checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; }
        try
        {
            var legacy = new Arm64Window(fixture, fixture);
            Check(!((Button)legacy.FindName("CreateButton")).IsEnabled, "an Intel-only runtime offers no ARM64 operations");
            legacy.Close();
            foreach (string component in new[] { "reims-ctl.exe", "qemu-system-aarch64.exe", "qemu-img.exe", "reims-vgpu-compile.exe" })
                File.WriteAllText(Path.Combine(fixture, component), "fixture");
            foreach (var (language, title) in new[] { ("zh-CN", "macOS 27"), ("en", "macOS 27"), ("ja", "macOS 27") })
            {
                app.ApplyLanguage(language);
                var window = new Arm64Window(fixture, fixture);
                var start = (Button)window.FindName("StartButton");
                var shutdown = (Button)window.FindName("ShutdownButton");
                var tools = (Button)window.FindName("ToolsButton");
                Check(!tools.IsEnabled && !string.IsNullOrWhiteSpace(tools.Content as string), language + " localized ARM64 tools default off");
                foreach (var suffix in new[] { "Hint", "Confirm", "Send", "Sending", "Sent", "Failed" })
                    Check(!string.IsNullOrWhiteSpace(window.FindResource("ArmTools" + suffix) as string), language + " ARM64 tools " + suffix);
                Check(window.Title.Contains(title), language + " ARM64 title");
                Check(!start.IsEnabled && !shutdown.IsEnabled && ((CheckBox)window.FindName("Network")).IsChecked == true, "no default boot and networking on");
                var ipsw = (ComboBox)window.FindName("Ipsw");
                Check(ipsw.IsEditable && ipsw.Text == "latest" && ipsw.Items.Contains("27.2.1"), "IPSW accepts a local path, latest and versions");
                var limit = (ComboBox)window.FindName("RootstockLimit");
                Check(Equals(limit.SelectedItem, 8) && limit.Items.Cast<int>().SequenceEqual([8, 12, 16])
                    && System.Windows.Automation.AutomationProperties.GetHelpText(limit).Contains("TCG"),
                    language + " creation offers the localized safe and experimental Rootstock limits");
                var create = typeof(Arm64Window).GetMethod("CreatePlan", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                foreach (var value in new[] { 8, 12, 16 })
                {
                    limit.SelectedItem = value;
                    var plan = (System.Diagnostics.ProcessStartInfo)create.Invoke(window, ["alpha", Path.Combine(fixture, "alpha")])!;
                    var flags = plan.ArgumentList;
                    int at = flags.IndexOf("--rootstock-cpu-limit");
                    Check((value == 8 ? at < 0 : at >= 0 && flags[at + 1] == value.ToString()) && flags[flags.IndexOf("--cpus") + 1] == "4",
                        language + " create forwards only an explicit limit and retains the CPU request");
                }
                var idle = new Arm64Control.Guest("alpha", fixture, "stopped");
                var live = new Arm64Control.Guest("beta", fixture, "running");
                window.ShowGuests([idle]);
                Check(start.IsEnabled && !shutdown.IsEnabled, "a stopped VM can be started");
                window.ShowGuests([idle, live]);
                Check(!tools.IsEnabled, "a different running VM never enables the selected VM's Guest Tools");
                Check(!start.IsEnabled && !shutdown.IsEnabled, "another running VM blocks start");
                window.ShowGuests([idle, live], live.Name);
                Check(tools.IsEnabled, "Guest Tools are offered for the selected running ARM64 VM");
                Check(!start.IsEnabled && shutdown.IsEnabled, "only the running selection can shut down");
                var selection = (TextBlock)window.FindName("Selection");
                foreach (var (id, label) in new[] { ("rootstock", "Rootstock"), ("tcg", "TCG") })
                {
                    window.ShowGuests([live with { Accelerator = id }]);
                    Check(selection.Text.Contains(label) && shutdown.IsEnabled && !start.IsEnabled,
                        language + " shows the live ARM64 " + label + " accelerator");
                }
                window.ShowGuests([live]);
                Check(!selection.Text.Contains("Rootstock") && !selection.Text.Contains("TCG"),
                    "a controller without telemetry does not imply an accelerator");
                window.ShowGuests([idle with { State = "unreadable" }]);
                Check(!tools.IsEnabled, "an unreadable ARM64 VM cannot receive the disc");
                Check(!start.IsEnabled && !shutdown.IsEnabled, "unknown state disables both actions");
                window.ShowGuests([]);
                Check(!tools.IsEnabled, "no selection means no Guest Tools transfer");
                Check(!start.IsEnabled && !shutdown.IsEnabled, "empty list clears all actions");
                // Hold a fake controller operation open without creating a process or a visible window.
                var pending = new TaskCompletionSource();
                var work = typeof(Arm64Window).GetMethod("Work", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var operation = (Task)work.Invoke(window, [new Func<Task>(() => pending.Task), "ArmStarting", true])!;
                bool closed = false;
                window.Closed += (_, _) => closed = true;
                window.Close();
                Check(closed && !operation.IsCompleted, "closing the dialog leaves an active first boot waiting in the background");
                pending.SetResult();
                Pump();
                operation.GetAwaiter().GetResult();
            }
            Check(!Directory.Exists(Path.Combine(fixture, "arm64")), "opening the window never creates a profile");
            Console.WriteLine($"{checks} ARM64 WPF checks passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { app.Shutdown(); Directory.Delete(fixture, true); }
    }
    static int DisplayCheck(string screen)
    {
        // Use the apphost with Manager's PerMonitorV2 manifest. A dotnet-hosted
        // test alone misses the second size change when the destination has a different DPI.
        var dir = Directory.CreateTempSubdirectory("weims-display-").FullName;
        var app = new App { CreateStartupWindow = false, ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        try
        {
            var window = new MainWindow(new MainViewModel(dir, null), detectOnLoad: false);
            if (!WindowPlacement.Place(window, screen) || window.ShowActivated)
                throw new Exception("Could not target requested display");
            window.Show(); Pump();
            var size = new Size(window.ActualWidth, window.ActualHeight);
            var top = window.PointToScreen(new Point(0, 0));
            var end = window.PointToScreen(new Point(size.Width, size.Height));
            var dpi = VisualTreeHelper.GetDpi(window);
            Console.WriteLine($"Display {screen}, DPI {dpi.PixelsPerInchX}, logical {size}, physical {top} to {end}");
            // The fixture desktop has at least 1280 x 840 logical pixels of usable space.
            if (Math.Abs(size.Width - 1280) > 1 || Math.Abs(size.Height - 840) > 1 ||
                Math.Abs(end.X - top.X - 1280 * dpi.DpiScaleX) > 2 || Math.Abs(end.Y - top.Y - 840 * dpi.DpiScaleY) > 2)
                throw new Exception("DPI was applied more than once");
            window.Close();
            return 0;
        }
        finally { app.Shutdown(); Directory.Delete(dir, true); }
    }

    static int StartupCheck(string[] args)
    {
        var app = new App(); app.InitializeComponent();
        int code = 1;
        app.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var window = (MainWindow)app.MainWindow;
                Console.WriteLine($"Startup: title={window.Title}; language={Text.Chinese}; theme={app.Theme}; resource={app.Resources.MergedDictionaries[0].Source}");
                if (window.Title != "Weims · Virtual Machine Manager" || Text.Chinese) throw new Exception("Fresh startup must use English.");
                if (app.Theme != "dark") throw new Exception("Startup must reload saved dark preference.");
                code=0; Console.WriteLine("PASS actual startup uses English and restores saved dark appearance");
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(code); }
        }, DispatcherPriority.ApplicationIdle);
        app.Run(); return code;
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject root) { for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i); yield return child; foreach(var item in Descendants(child))yield return item;} }
    static void Pump() => Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    static void Shot(Window w,string file)
    {
        w.UpdateLayout(); var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32); bitmap.Render(w);
        var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream=File.Create(file); encoder.Save(stream);
    }
}
