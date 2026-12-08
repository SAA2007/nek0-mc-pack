using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Nek0Updater
{
    static class Program
    {
        public const string UpdaterVersion = "2.0.0";
        public static readonly string[] ManifestUrls = new string[]
        {
            "https://raw.githubusercontent.com/SAA2007/nek0-mc-pack/main/manifest.json",
            "https://cdn.jsdelivr.net/gh/SAA2007/nek0-mc-pack@main/manifest.json"
        };
        public static readonly string[] EndpointsUrls = new string[]
        {
            "https://raw.githubusercontent.com/SAA2007/nek0-mc-pack/main/endpoints.json",
            "https://cdn.jsdelivr.net/gh/SAA2007/nek0-mc-pack@main/endpoints.json"
        };

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            ServicePointManager.DefaultConnectionLimit = 8;
            ServicePointManager.Expect100Continue = false;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool autoMode = false;
            bool setupMode = false;
            bool skipSelfUpdate = false;
            bool dryRun = false;
            bool noLaunch = false;
            string instanceArg = null;
            string profileArg = null;
            string skDirArg = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--auto") autoMode = true;
                else if (a == "--setup") setupMode = true;
                else if (a == "--skip-self-update") skipSelfUpdate = true;
                else if (a == "--dry-run") dryRun = true;
                else if (a == "--no-launch") noLaunch = true;
                else if (a == "--instance" && i + 1 < args.Length) instanceArg = args[++i];
                else if (a == "--profile" && i + 1 < args.Length) profileArg = args[++i];
                else if (a == "--sklauncher-dir" && i + 1 < args.Length) skDirArg = args[++i];
            }

            CleanupOldSelfExe();

            if (autoMode)
            {
                string instDir = string.IsNullOrEmpty(instanceArg)
                    ? AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/')
                    : Path.GetFullPath(instanceArg);
                return RunAutoMode(instDir, profileArg, skipSelfUpdate, dryRun, args);
            }

            if (setupMode)
            {
                return RunSetupMode(skDirArg, instanceArg, profileArg, skipSelfUpdate, dryRun, noLaunch, args);
            }

            Application.Run(new MainForm(skDirArg, instanceArg, profileArg, skipSelfUpdate, dryRun, noLaunch));
            return 0;
        }

        static int RunSetupMode(string skDirArg, string instanceArg, string profileArg, bool skipSelfUpdate, bool dryRun, bool noLaunch, string[] origArgs)
        {
            AutoForm form = new AutoForm();
            int resultCode = 0;

            Thread worker = new Thread(delegate()
            {
                try
                {
                    SyncEngine engine = new SyncEngine(delegate(string msg, int pct)
                    {
                        form.UpdateStatus(msg, pct);
                    }, skDirArg);

                    if (!skipSelfUpdate && !dryRun)
                    {
                        int selfUpd = engine.TrySelfUpdate(origArgs);
                        if (selfUpd >= 0)
                        {
                            resultCode = selfUpd;
                            form.CloseSafe();
                            return;
                        }
                    }

                    string gpuName;
                    bool hasRtx = HardwareInfo.DetectHasRtxGpu(out gpuName);
                    int ramGb;
                    int recMemMb = HardwareInfo.DetectRecommendedMemoryMb(out ramGb);
                    string profile = string.IsNullOrEmpty(profileArg) ? (hasRtx ? "rtx" : "friends") : profileArg;

                    form.UpdateStatus("Checking SKlauncher & fetching manifest...", 5);
                    engine.EnsureSklauncherClosed();
                    Dictionary<string, object> manifest = engine.FetchManifest();

                    string resolvedInstDir;
                    string targetId = string.IsNullOrEmpty(instanceArg) ? "__CREATE_NEW__" : "";
                    engine.EnsureSklauncherInstanceAndHook(instanceArg, targetId, recMemMb, manifest, true, out resolvedInstDir);
                    engine.InstallSelfAndConfig(resolvedInstDir, profile);
                    engine.SyncInstance(resolvedInstDir, profile, dryRun);

                    if (!noLaunch)
                    {
                        form.UpdateStatus("Opening SKlauncher...", 99);
                        engine.TryLaunchSklauncher();
                    }
                    form.UpdateStatus("Setup complete!", 100);
                    Thread.Sleep(300);
                }
                catch (Exception ex)
                {
                    resultCode = 1;
                    try
                    {
                        string errLog = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "nek0-setup-error.log");
                        File.WriteAllText(errLog, ex.ToString());
                    }
                    catch { }
                }
                finally
                {
                    form.CloseSafe();
                }
            });
            worker.IsBackground = true;
            form.Shown += delegate { worker.Start(); };
            Application.Run(form);
            return resultCode;
        }

        static void CleanupOldSelfExe()
        {
            try
            {
                string selfDir = Path.GetDirectoryName(Application.ExecutablePath);
                string oldPath = Path.Combine(selfDir, "nek0-updater.old.exe");
                if (File.Exists(oldPath)) File.Delete(oldPath);
            }
            catch { }
        }

        static int RunAutoMode(string instDir, string profileOverride, bool skipSelfUpdate, bool dryRun, string[] origArgs)
        {
            AutoForm form = new AutoForm();
            int resultCode = 0;

            Thread worker = new Thread(delegate()
            {
                try
                {
                    SyncEngine engine = new SyncEngine(delegate(string msg, int pct)
                    {
                        form.UpdateStatus(msg, pct);
                    });

                    if (!skipSelfUpdate && !dryRun)
                    {
                        int selfUpd = engine.TrySelfUpdate(origArgs);
                        if (selfUpd >= 0)
                        {
                            resultCode = selfUpd;
                            form.CloseSafe();
                            return;
                        }
                    }

                    string profile = profileOverride;
                    if (string.IsNullOrEmpty(profile))
                    {
                        profile = engine.ReadConfiguredProfile(instDir);
                    }
                    if (string.IsNullOrEmpty(profile)) profile = "friends";

                    engine.SyncInstance(instDir, profile, dryRun);
                    form.UpdateStatus("Up to date! Launching Minecraft...", 100);
                    Thread.Sleep(350);
                }
                catch (Exception ex)
                {
                    try
                    {
                        string logPath = Path.Combine(instDir, "nek0-updater.log");
                        File.AppendAllText(logPath, string.Format("[{0}] AUTO ERROR (launching anyway): {1}\r\n", DateTime.Now.ToString("s"), ex.ToString()));
                    }
                    catch { }
                    form.UpdateStatus("Offline or update skipped; launching Minecraft...", 100);
                    Thread.Sleep(500);
                }
                finally
                {
                    form.CloseSafe();
                }
            });
            worker.IsBackground = true;
            form.Shown += delegate { worker.Start(); };
            Application.Run(form);
            return resultCode;
        }
    }

    sealed class AutoForm : Form
    {
        private readonly Label _lbl;
        private readonly ProgressBar _bar;

        public AutoForm()
        {
            this.Text = "nek0 Vanilla+ Sync";
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.ClientSize = new Size(440, 105);
            this.TopMost = true;

            _lbl = new Label();
            _lbl.Location = new Point(16, 16);
            _lbl.Size = new Size(408, 36);
            _lbl.Text = "Checking nek0 Vanilla+ updates...";
            this.Controls.Add(_lbl);

            _bar = new ProgressBar();
            _bar.Location = new Point(16, 60);
            _bar.Size = new Size(408, 22);
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            this.Controls.Add(_bar);
        }

        public void UpdateStatus(string text, int pct)
        {
            if (this.IsDisposed) return;
            try
            {
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action<string, int>(UpdateStatus), text, pct);
                    return;
                }
                _lbl.Text = text;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                _bar.Value = pct;
            }
            catch { }
        }

        public void CloseSafe()
        {
            if (this.IsDisposed) return;
            try
            {
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action(CloseSafe));
                    return;
                }
                this.Close();
            }
            catch { }
        }
    }

    static class HardwareInfo
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX()
            {
                this.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        public static bool DetectHasRtxGpu(out string gpuName)
        {
            gpuName = "Integrated / Non-RTX GPU";
            string firstOther = null;
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (key != null)
                    {
                        foreach (string sub in key.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey sk = key.OpenSubKey(sub))
                                {
                                    if (sk == null) continue;
                                    object descObj = sk.GetValue("DriverDesc");
                                    if (descObj == null) continue;
                                    string desc = descObj.ToString().Trim();
                                    if (string.IsNullOrEmpty(desc)) continue;
                                    if (desc.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        gpuName = desc;
                                        return true;
                                    }
                                    if (firstOther == null && desc.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) < 0)
                                    {
                                        firstOther = desc;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
            if (firstOther != null) gpuName = firstOther;
            return false;
        }

        public static int DetectRecommendedMemoryMb(out int totalRamGb)
        {
            totalRamGb = 8;
            try
            {
                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(mem))
                {
                    totalRamGb = (int)Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0));
                    if (totalRamGb >= 14) return 8192;
                    if (totalRamGb >= 10) return 6144;
                    return 4096;
                }
            }
            catch { }
            return 4096;
        }
    }

    sealed class SkInstance
    {
        public string Id;
        public string Name;
        public string GameType;
        public string MinecraftVersion;
        public string LoaderVersion;
        public string Directory;
        public bool CustomLaunchHooks;
        public string PreLaunchCommand;
    }

    sealed class MainForm : Form
    {
        private readonly ComboBox _cmbInstances;
        private readonly TextBox _txtPath;
        private readonly RadioButton _rbFriends;
        private readonly RadioButton _rbRtx;
        private readonly CheckBox _cbHook;
        private readonly Label _lblHw;
        private readonly Label _lblLoaderWarn;
        private readonly Label _lblPing;
        private readonly ProgressBar _bar;
        private readonly TextBox _txtLog;
        private readonly Button _btnInstall;
        private readonly Button _btnPing;
        private readonly List<SkInstance> _instances = new List<SkInstance>();
        private readonly string _skDirArg;
        private readonly bool _skipSelfUpdate;
        private readonly bool _dryRun;
        private readonly bool _noLaunch;
        private readonly int _recMemMb;
        private bool _busy = false;

        public MainForm(string skDirArg, string initialInst, string initialProfile, bool skipSelfUpdate, bool dryRun, bool noLaunch)
        {
            _skDirArg = skDirArg;
            _skipSelfUpdate = skipSelfUpdate;
            _dryRun = dryRun;
            _noLaunch = noLaunch;

            string gpuName;
            bool hasRtx = HardwareInfo.DetectHasRtxGpu(out gpuName);
            int ramGb;
            _recMemMb = HardwareInfo.DetectRecommendedMemoryMb(out ramGb);

            bool pickRtx = string.IsNullOrEmpty(initialProfile) ? hasRtx : (initialProfile == "rtx");

            this.Text = "nek0 Vanilla+ 1-Click Installer & Updater v" + Program.UpdaterVersion;
            this.ClientSize = new Size(640, 548);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Segoe UI", 9F);

            int y = 12;
            _lblHw = new Label();
            _lblHw.Location = new Point(16, y);
            _lblHw.Size = new Size(608, 20);
            _lblHw.ForeColor = Color.DarkBlue;
            _lblHw.Text = string.Format("Detected: {0} | {1} GB RAM (will configure {2} MB + Generational ZGC)", gpuName, ramGb, _recMemMb);
            this.Controls.Add(_lblHw);
            y += 24;

            Label l1 = new Label();
            l1.Text = "SKlauncher Fabric 1.21.1 Instance:";
            l1.Location = new Point(16, y);
            l1.Size = new Size(300, 20);
            this.Controls.Add(l1);
            y += 22;

            _cmbInstances = new ComboBox();
            _cmbInstances.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbInstances.Location = new Point(16, y);
            _cmbInstances.Size = new Size(510, 24);
            _cmbInstances.SelectedIndexChanged += delegate { OnInstanceSelected(); };
            this.Controls.Add(_cmbInstances);

            Button btnRefresh = new Button();
            btnRefresh.Text = "Refresh";
            btnRefresh.Location = new Point(534, y - 1);
            btnRefresh.Size = new Size(90, 26);
            btnRefresh.Click += delegate { LoadSkInstances(null); };
            this.Controls.Add(btnRefresh);
            y += 32;

            Label l2 = new Label();
            l2.Text = "Instance Folder:";
            l2.Location = new Point(16, y);
            l2.Size = new Size(120, 20);
            this.Controls.Add(l2);
            y += 20;

            _txtPath = new TextBox();
            _txtPath.Location = new Point(16, y);
            _txtPath.Size = new Size(510, 24);
            this.Controls.Add(_txtPath);

            Button btnBrowse = new Button();
            btnBrowse.Text = "Browse...";
            btnBrowse.Location = new Point(534, y - 1);
            btnBrowse.Size = new Size(90, 26);
            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    if (Directory.Exists(_txtPath.Text)) fbd.SelectedPath = _txtPath.Text;
                    if (fbd.ShowDialog() == DialogResult.OK) _txtPath.Text = fbd.SelectedPath;
                }
            };
            this.Controls.Add(btnBrowse);
            y += 30;

            _lblLoaderWarn = new Label();
            _lblLoaderWarn.Location = new Point(16, y);
            _lblLoaderWarn.Size = new Size(608, 20);
            _lblLoaderWarn.ForeColor = Color.DarkGreen;
            _lblLoaderWarn.Text = "";
            this.Controls.Add(_lblLoaderWarn);
            y += 24;

            GroupBox gb = new GroupBox();
            gb.Text = "Modpack Profile (auto-selected for your GPU)";
            gb.Location = new Point(16, y);
            gb.Size = new Size(608, 72);
            _rbFriends = new RadioButton();
            _rbFriends.Text = "Friends (i5 / i7 Integrated GPU) — 30 FPS + QoL + Controller + Voice Chat mods";
            _rbFriends.Location = new Point(14, 22);
            _rbFriends.Size = new Size(580, 20);
            _rbFriends.Checked = !pickRtx;
            _rbRtx = new RadioButton();
            _rbRtx.Text = "Special RTX (RTX GPU) — 43 mods + Bliss/Complementary Shaders + Distant Horizons";
            _rbRtx.Location = new Point(14, 44);
            _rbRtx.Size = new Size(580, 20);
            _rbRtx.Checked = pickRtx;
            gb.Controls.Add(_rbFriends);
            gb.Controls.Add(_rbRtx);
            this.Controls.Add(gb);
            y += 80;

            _cbHook = new CheckBox();
            _cbHook.Text = "Auto-update on every Play click (closes SKlauncher briefly, sets RAM/ZGC + hook, reopens SKlauncher)";
            _cbHook.Location = new Point(16, y);
            _cbHook.Size = new Size(608, 22);
            _cbHook.Checked = true;
            this.Controls.Add(_cbHook);
            y += 28;

            _btnInstall = new Button();
            _btnInstall.Text = "Auto-Setup && Open SKlauncher";
            _btnInstall.Location = new Point(16, y);
            _btnInstall.Size = new Size(235, 32);
            _btnInstall.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            _btnInstall.Click += delegate { StartInstall(); };
            this.Controls.Add(_btnInstall);

            _btnPing = new Button();
            _btnPing.Text = "Test Server Paths";
            _btnPing.Location = new Point(260, y);
            _btnPing.Size = new Size(130, 32);
            _btnPing.Click += delegate { RunPingTest(); };
            this.Controls.Add(_btnPing);

            _lblPing = new Label();
            _lblPing.Location = new Point(398, y + 6);
            _lblPing.Size = new Size(226, 24);
            _lblPing.Text = "Click 'Test Server Paths' to check latency.";
            this.Controls.Add(_lblPing);
            y += 40;

            _bar = new ProgressBar();
            _bar.Location = new Point(16, y);
            _bar.Size = new Size(608, 20);
            this.Controls.Add(_bar);
            y += 28;

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.ReadOnly = true;
            _txtLog.Location = new Point(16, y);
            _txtLog.Size = new Size(608, 175);
            _txtLog.Font = new Font("Consolas", 8.5F);
            this.Controls.Add(_txtLog);

            LoadSkInstances(initialInst);
        }

        private void Log(string line)
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action<string>(Log), line);
                return;
            }
            _txtLog.AppendText(line + "\r\n");
        }

        private void SetProgress(int pct)
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action<int>(SetProgress), pct);
                return;
            }
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;
            _bar.Value = pct;
        }

        private void LoadSkInstances(string initialInst)
        {
            _cmbInstances.Items.Clear();
            _instances.Clear();
            string skDir = SyncEngine.ResolveSkDir(_skDirArg);
            try
            {
                string skJsonPath = SyncEngine.GetSkInstancesJsonPath(skDir);
                if (File.Exists(skJsonPath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(skJsonPath, Encoding.UTF8));
                    IList arr = root.ContainsKey("instances") ? (root["instances"] as IList) : null;
                    if (arr != null)
                    {
                        foreach (object item in arr)
                        {
                            Dictionary<string, object> d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            SkInstance si = new SkInstance();
                            si.Id = GetStr(d, "id");
                            si.Name = GetStr(d, "name");
                            si.GameType = GetStr(d, "gameType");
                            si.MinecraftVersion = GetStr(d, "minecraftVersion");
                            si.LoaderVersion = GetStr(d, "loaderVersion");
                            si.Directory = GetStr(d, "directory");
                            si.CustomLaunchHooks = GetBool(d, "customLaunchHooks");
                            si.PreLaunchCommand = GetStr(d, "preLaunchCommand");

                            if (si.GameType == "fabric" && si.MinecraftVersion == "1.21.1")
                            {
                                _instances.Add(si);
                                _cmbInstances.Items.Add(string.Format("{0} (Fabric {1})", si.Name, si.LoaderVersion));
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Could not read SKlauncher instances.json: " + ex.Message);
            }

            SkInstance createNew = new SkInstance();
            createNew.Id = "__CREATE_NEW__";
            createNew.Name = "nek0 Vanilla+ SMP";
            createNew.GameType = "fabric";
            createNew.MinecraftVersion = "1.21.1";
            createNew.LoaderVersion = "0.20.1";
            createNew.Directory = Path.Combine(Path.Combine(skDir, "instances"), "nek0-vanilla-plus");
            _instances.Add(createNew);
            _cmbInstances.Items.Add("<Create new \"nek0 Vanilla+ SMP\" (Fabric 1.21.1 / 0.20.1) automatically>");

            if (!string.IsNullOrEmpty(initialInst))
            {
                _txtPath.Text = Path.GetFullPath(initialInst);
                _lblLoaderWarn.ForeColor = Color.DarkGreen;
                _lblLoaderWarn.Text = "Using specified instance folder.";
            }
            else if (_instances.Count > 1)
            {
                _cmbInstances.SelectedIndex = 0;
            }
            else
            {
                _cmbInstances.SelectedIndex = _instances.Count - 1;
            }
        }

        private void OnInstanceSelected()
        {
            int idx = _cmbInstances.SelectedIndex;
            if (idx < 0 || idx >= _instances.Count) return;
            SkInstance si = _instances[idx];
            _txtPath.Text = si.Directory;
            if (si.Id == "__CREATE_NEW__")
            {
                _lblLoaderWarn.ForeColor = Color.DarkGreen;
                _lblLoaderWarn.Text = "Will auto-create Fabric 1.21.1 (Loader 0.20.1) instance + Generational ZGC + hook.";
                return;
            }
            if (!string.IsNullOrEmpty(si.LoaderVersion))
            {
                if (SyncEngine.CompareDottedVersion(si.LoaderVersion, "0.18.0") < 0)
                {
                    _lblLoaderWarn.ForeColor = Color.DarkOrange;
                    _lblLoaderWarn.Text = string.Format("Fabric Loader {0} < 0.18.0 — will auto-upgrade to 0.20.1 for Controlify.", si.LoaderVersion);
                }
                else
                {
                    _lblLoaderWarn.ForeColor = Color.DarkGreen;
                    _lblLoaderWarn.Text = string.Format("Fabric 1.21.1 (Loader {0}) OK.", si.LoaderVersion);
                }
            }
        }

        private void RunPingTest()
        {
            _btnPing.Enabled = false;
            _lblPing.Text = "Testing paths...";
            Thread t = new Thread(delegate()
            {
                try
                {
                    SyncEngine eng = new SyncEngine(null);
                    Dictionary<string, object> ep = eng.FetchEndpoints();
                    string f06 = GetDictStr(ep, "f06_host", "10.42.0.1");
                    int f06Port = GetDictInt(ep, "f06_port", 25565);
                    string uni = GetDictStr(ep, "uni_host", "10.1.186.53");
                    int uniPort = GetDictInt(ep, "uni_port", 25565);
                    string proxy = GetDictStr(ep, "proxy_host", "mcgraw-necessary.tun.ply.gg");
                    int proxyPort = GetDictInt(ep, "proxy_port", 25565);

                    int msF06 = SyncEngine.TcpPing(f06, f06Port, 500);
                    int msUni = SyncEngine.TcpPing(uni, uniPort, 700);
                    int msProxy = SyncEngine.TcpPing(proxy, proxyPort, 1500);

                    string summary = string.Format("F-06: {0} | Uni: {1} | Proxy: {2}",
                        msF06 >= 0 ? msF06 + "ms" : "no",
                        msUni >= 0 ? msUni + "ms" : "no",
                        msProxy >= 0 ? msProxy + "ms" : "no");
                    this.BeginInvoke(new Action(delegate
                    {
                        _lblPing.Text = summary;
                        _btnPing.Enabled = true;
                    }));
                    Log("Path check -> " + summary);
                }
                catch (Exception ex)
                {
                    this.BeginInvoke(new Action(delegate
                    {
                        _lblPing.Text = "Ping check failed.";
                        _btnPing.Enabled = true;
                    }));
                    Log("Ping error: " + ex.Message);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void StartInstall()
        {
            if (_busy) return;
            string instDir = _txtPath.Text.Trim();
            int selIdx = _cmbInstances.SelectedIndex;
            string selectedId = (selIdx >= 0 && selIdx < _instances.Count) ? _instances[selIdx].Id : "";
            bool createNewSelected = (selectedId == "__CREATE_NEW__");

            if (string.IsNullOrEmpty(instDir))
            {
                MessageBox.Show("Please select or browse to an instance folder.", "nek0 Updater", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string profile = _rbRtx.Checked ? "rtx" : "friends";
            bool registerHook = _cbHook.Checked;

            _busy = true;
            _btnInstall.Enabled = false;
            _txtLog.Clear();
            SetProgress(0);

            Thread t = new Thread(delegate()
            {
                try
                {
                    SyncEngine engine = new SyncEngine(delegate(string msg, int pct)
                    {
                        Log(msg);
                        SetProgress(pct);
                    }, _skDirArg);

                    if (!_skipSelfUpdate && !_dryRun)
                    {
                        string[] fwd = new string[] { "--instance", instDir, "--profile", profile };
                        int selfCode = engine.TrySelfUpdate(fwd);
                        if (selfCode >= 0)
                        {
                            this.BeginInvoke(new Action(delegate { this.Close(); }));
                            return;
                        }
                    }

                    bool skWasClosed = false;
                    if (registerHook || createNewSelected)
                    {
                        skWasClosed = engine.EnsureSklauncherClosed();
                    }

                    Dictionary<string, object> manifest = engine.FetchManifest();
                    string resolvedInstDir = instDir;
                    if (registerHook || createNewSelected)
                    {
                        string skMsg = engine.EnsureSklauncherInstanceAndHook(instDir, selectedId, _recMemMb, manifest, createNewSelected, out resolvedInstDir);
                        Log(skMsg);
                    }
                    else if (!Directory.Exists(resolvedInstDir))
                    {
                        Directory.CreateDirectory(resolvedInstDir);
                    }

                    engine.InstallSelfAndConfig(resolvedInstDir, profile);
                    engine.SyncInstance(resolvedInstDir, profile, _dryRun);

                    if (!_noLaunch && (skWasClosed || createNewSelected))
                    {
                        if (engine.TryLaunchSklauncher()) Log("Reopened SKlauncher.");
                    }

                    SetProgress(100);
                    Log("DONE! Just click Play on your Fabric 1.21.1 instance in SKlauncher.");
                    this.BeginInvoke(new Action(delegate
                    {
                        MessageBox.Show("nek0 Vanilla+ is set up and ready to play!", "nek0 Updater", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }));
                }
                catch (Exception ex)
                {
                    Log("ERROR: " + ex.ToString());
                    this.BeginInvoke(new Action(delegate
                    {
                        MessageBox.Show("Setup failed:\n" + ex.Message, "nek0 Updater", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }));
                }
                finally
                {
                    this.BeginInvoke(new Action(delegate
                    {
                        _busy = false;
                        _btnInstall.Enabled = true;
                    }));
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) ? v.ToString() : "";
        }

        private static bool GetBool(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v is bool) return (bool)v;
            return false;
        }

        private static string GetDictStr(Dictionary<string, object> d, string key, string defVal)
        {
            string s = GetStr(d, key);
            return string.IsNullOrEmpty(s) ? defVal : s;
        }

        private static int GetDictInt(Dictionary<string, object> d, string key, int defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                int iv;
                if (int.TryParse(v.ToString(), out iv)) return iv;
            }
            return defVal;
        }
    }

    sealed class SyncEngine
    {
        private readonly Action<string, int> _progress;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly string _skDir;
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public SyncEngine(Action<string, int> progress) : this(progress, null) { }

        public SyncEngine(Action<string, int> progress, string skDirOverride)
        {
            _progress = progress;
            _skDir = ResolveSkDir(skDirOverride);
            _json.MaxJsonLength = 32 * 1024 * 1024;
        }

        private void Report(string msg, int pct)
        {
            if (_progress != null) _progress(msg, pct);
        }

        public static string ResolveSkDir(string overrideDir)
        {
            if (!string.IsNullOrEmpty(overrideDir)) return Path.GetFullPath(overrideDir);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, ".sklauncher");
        }

        public static string GetSkInstancesJsonPath(string skDir)
        {
            return Path.Combine(skDir, "instances.json");
        }

        public bool EnsureSklauncherClosed()
        {
            Process[] javaProcs = Process.GetProcessesByName("javaw");
            if (javaProcs != null && javaProcs.Length > 0)
            {
                throw new InvalidOperationException("Minecraft (javaw.exe) is currently running! Close Minecraft first and click Auto-Setup again.");
            }
            Process[] skProcs = Process.GetProcessesByName("sklauncher");
            if (skProcs == null || skProcs.Length == 0) return false;

            Report("Closing SKlauncher so settings save cleanly...", 3);
            foreach (Process p in skProcs)
            {
                try { p.CloseMainWindow(); } catch { }
            }
            DateTime deadline = DateTime.UtcNow.AddSeconds(2.5);
            while (DateTime.UtcNow < deadline)
            {
                Process[] rem = Process.GetProcessesByName("sklauncher");
                if (rem == null || rem.Length == 0) return true;
                Thread.Sleep(150);
            }
            foreach (Process p in Process.GetProcessesByName("sklauncher"))
            {
                try { p.Kill(); p.WaitForExit(2000); } catch { }
            }
            return true;
        }

        public bool TryLaunchSklauncher()
        {
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string exe = Path.Combine(Path.Combine(Path.Combine(localAppData, "Programs"), "sklauncher"), "sklauncher.exe");
                if (File.Exists(exe))
                {
                    ProcessStartInfo psi = new ProcessStartInfo(exe);
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public void EnsureFabricVersionJsonInstalled(Dictionary<string, object> manifest)
        {
            object fvObj;
            if (manifest == null || !manifest.TryGetValue("fabric_version_json", out fvObj)) return;
            Dictionary<string, object> fv = fvObj as Dictionary<string, object>;
            if (fv == null) return;

            string verId = GetStr(fv, "id");
            string sha = GetStr(fv, "sha256").ToLowerInvariant();
            List<string> urls = GetUrls(fv);
            if (string.IsNullOrEmpty(verId) || urls.Count == 0) return;

            string verDir = Path.Combine(Path.Combine(_skDir, "versions"), verId);
            if (!Directory.Exists(verDir)) Directory.CreateDirectory(verDir);
            string jsonPath = Path.Combine(verDir, verId + ".json");
            if (!File.Exists(jsonPath) || (!string.IsNullOrEmpty(sha) && !string.Equals(ComputeSha256(jsonPath), sha, StringComparison.OrdinalIgnoreCase)))
            {
                Report("Installing Fabric Loader 0.20.1 metadata...", 6);
                DownloadVerified(urls, sha, jsonPath);
            }
            string markerPath = Path.Combine(verDir, ".sklauncher");
            if (!File.Exists(markerPath)) File.WriteAllBytes(markerPath, new byte[0]);
        }

        public string EnsureSklauncherInstanceAndHook(string selectedInstDir, string selectedId, int memMb, Dictionary<string, object> manifest, bool createNewIfNeeded, out string resolvedInstDir)
        {
            EnsureFabricVersionJsonInstalled(manifest);
            resolvedInstDir = selectedInstDir;

            string skPath = GetSkInstancesJsonPath(_skDir);
            Dictionary<string, object> root;
            if (File.Exists(skPath))
            {
                root = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(skPath, Encoding.UTF8));
            }
            else
            {
                if (!Directory.Exists(_skDir)) Directory.CreateDirectory(_skDir);
                root = new Dictionary<string, object>();
            }

            ArrayList list = new ArrayList();
            IList existingArr = root.ContainsKey("instances") ? (root["instances"] as IList) : null;
            if (existingArr != null)
            {
                foreach (object o in existingArr) list.Add(o);
            }

            string normInst = string.IsNullOrEmpty(selectedInstDir) ? "" : Path.GetFullPath(selectedInstDir).TrimEnd('\\', '/');
            Dictionary<string, object> matchedDict = null;
            if (!createNewIfNeeded)
            {
                foreach (object item in list)
                {
                    Dictionary<string, object> d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    string id = GetStr(d, "id");
                    string dir = GetStr(d, "directory");
                    if (!string.IsNullOrEmpty(selectedId) && selectedId != "__CREATE_NEW__" && id == selectedId)
                    {
                        matchedDict = d;
                        break;
                    }
                    if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(normInst))
                    {
                        string dNorm = Path.GetFullPath(dir).TrimEnd('\\', '/');
                        if (string.Equals(dNorm, normInst, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedDict = d;
                            break;
                        }
                    }
                }
            }

            string statusMsg;
            if (matchedDict != null)
            {
                string dirVal = GetStr(matchedDict, "directory");
                if (!string.IsNullOrEmpty(dirVal)) resolvedInstDir = dirVal;
                string loaderVer = GetStr(matchedDict, "loaderVersion");
                if (string.IsNullOrEmpty(loaderVer) || CompareDottedVersion(loaderVer, "0.18.0") < 0)
                {
                    matchedDict["versionId"] = "fabric-loader-0.20.1-1.21.1";
                    matchedDict["loaderVersion"] = "0.20.1";
                }
                matchedDict["customLaunchHooks"] = true;
                matchedDict["preLaunchCommand"] = "nek0-updater.exe --auto";
                if (GetLong(matchedDict, "memoryMax") <= 0) matchedDict["memoryMax"] = memMb;
                IList jvmArr = matchedDict.ContainsKey("jvmArgs") ? (matchedDict["jvmArgs"] as IList) : null;
                if (jvmArr == null || jvmArr.Count == 0)
                {
                    matchedDict["jvmArgs"] = new string[] { "-XX:+UseZGC", "-XX:+ZGenerational" };
                }
                statusMsg = string.Format("Updated SKlauncher instance '{0}' (RAM={1}MB, ZGC, pre-launch hook).", GetStr(matchedDict, "name"), GetLong(matchedDict, "memoryMax"));
            }
            else if (createNewIfNeeded)
            {
                string baseId = "nek0-vanilla-plus";
                string newId = baseId;
                int suffix = 2;
                HashSet<string> usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (object item in list)
                {
                    Dictionary<string, object> d = item as Dictionary<string, object>;
                    if (d != null) usedIds.Add(GetStr(d, "id"));
                }
                while (usedIds.Contains(newId))
                {
                    newId = baseId + "-" + suffix.ToString();
                    suffix++;
                }

                string instRoot = Path.Combine(_skDir, "instances");
                resolvedInstDir = Path.Combine(instRoot, newId);
                if (!Directory.Exists(resolvedInstDir)) Directory.CreateDirectory(resolvedInstDir);

                Dictionary<string, object> newInst = new Dictionary<string, object>();
                newInst["id"] = newId;
                newInst["name"] = "nek0 Vanilla+ SMP";
                newInst["type"] = "custom";
                newInst["installComplete"] = true;
                newInst["icon"] = "Grass";
                newInst["versionId"] = "fabric-loader-0.20.1-1.21.1";
                newInst["gameType"] = "fabric";
                newInst["minecraftVersion"] = "1.21.1";
                newInst["loaderVersion"] = "0.20.1";
                newInst["directory"] = resolvedInstDir;
                newInst["createdAt"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
                newInst["playTime"] = 0;
                newInst["sessionCount"] = 0;
                newInst["memoryMax"] = memMb;
                newInst["customLaunchHooks"] = true;
                newInst["preLaunchCommand"] = "nek0-updater.exe --auto";
                newInst["jvmArgs"] = new string[] { "-XX:+UseZGC", "-XX:+ZGenerational" };
                list.Add(newInst);
                statusMsg = string.Format("Auto-created SKlauncher instance 'nek0 Vanilla+ SMP' (Fabric 1.21.1 / 0.20.1, {0} MB + ZGC + hook).", memMb);
            }
            else
            {
                if (!Directory.Exists(resolvedInstDir)) Directory.CreateDirectory(resolvedInstDir);
                return "Instance folder is outside SKlauncher instances.json; synced mods/configs without modifying SKlauncher.";
            }

            root["instances"] = list.ToArray();
            string tmp = skPath + ".tmp";
            File.WriteAllText(tmp, _json.Serialize(root), Utf8NoBom);
            if (File.Exists(skPath)) File.Replace(tmp, skPath, skPath + ".bak", true);
            else File.Move(tmp, skPath);
            return statusMsg;
        }

        public string ReadConfiguredProfile(string instDir)
        {
            string cfgPath = Path.Combine(instDir, "nek0-config.json");
            if (!File.Exists(cfgPath)) return null;
            try
            {
                Dictionary<string, object> d = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath, Encoding.UTF8));
                object v;
                if (d != null && d.TryGetValue("profile", out v) && v != null) return v.ToString();
            }
            catch { }
            return null;
        }

        public void InstallSelfAndConfig(string instDir, string profile)
        {
            if (!Directory.Exists(instDir)) Directory.CreateDirectory(instDir);
            string targetExe = Path.Combine(instDir, "nek0-updater.exe");
            string selfExe = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(selfExe), Path.GetFullPath(targetExe), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(selfExe, targetExe, true);
                Report("Copied nek0-updater.exe into instance folder.", 8);
            }
            Dictionary<string, object> cfg = new Dictionary<string, object>();
            cfg["profile"] = profile;
            File.WriteAllText(Path.Combine(instDir, "nek0-config.json"), _json.Serialize(cfg), Utf8NoBom);
        }

        public Dictionary<string, object> FetchManifest()
        {
            string txt = DownloadStringWithFallback(Program.ManifestUrls);
            return _json.Deserialize<Dictionary<string, object>>(txt);
        }

        public Dictionary<string, object> FetchEndpoints()
        {
            string txt = DownloadStringWithFallback(Program.EndpointsUrls);
            return _json.Deserialize<Dictionary<string, object>>(txt);
        }

        public int TrySelfUpdate(string[] origArgs)
        {
            Dictionary<string, object> manifest = FetchManifest();
            object updObj;
            if (!manifest.TryGetValue("updater", out updObj)) return -1;
            Dictionary<string, object> upd = updObj as Dictionary<string, object>;
            if (upd == null) return -1;

            string remoteVer = GetStr(upd, "version");
            if (!string.IsNullOrEmpty(remoteVer) && CompareDottedVersion(remoteVer, Program.UpdaterVersion) <= 0) return -1;

            string remoteSha = GetStr(upd, "sha256").ToLowerInvariant();
            if (string.IsNullOrEmpty(remoteSha)) return -1;

            string selfPath = Application.ExecutablePath;
            string localSha = ComputeSha256(selfPath);
            if (string.Equals(localSha, remoteSha, StringComparison.OrdinalIgnoreCase)) return -1;

            List<string> urls = GetUrls(upd);
            if (urls.Count == 0) return -1;

            Report("Updating nek0-updater.exe...", 5);
            string selfDir = Path.GetDirectoryName(selfPath);
            string newPath = Path.Combine(selfDir, "nek0-updater.new.exe");
            string oldPath = Path.Combine(selfDir, "nek0-updater.old.exe");

            DownloadVerified(urls, remoteSha, newPath);
            if (File.Exists(oldPath)) File.Delete(oldPath);
            File.Move(selfPath, oldPath);
            File.Move(newPath, selfPath);

            StringBuilder sb = new StringBuilder();
            sb.Append("--skip-self-update");
            if (origArgs != null)
            {
                foreach (string a in origArgs)
                {
                    if (a == "--skip-self-update") continue;
                    sb.Append(" ");
                    if (a.IndexOf(' ') >= 0) sb.Append("\"").Append(a).Append("\"");
                    else sb.Append(a);
                }
            }

            ProcessStartInfo psi = new ProcessStartInfo(selfPath, sb.ToString());
            psi.WorkingDirectory = Environment.CurrentDirectory;
            psi.UseShellExecute = false;
            Process p = Process.Start(psi);
            p.WaitForExit();
            return p.ExitCode;
        }

        public void SyncInstance(string instDir, string profile, bool dryRun)
        {
            Report("Fetching modpack manifest & server endpoints...", 10);
            Dictionary<string, object> manifest = FetchManifest();
            Dictionary<string, object> endpoints = FetchEndpoints();

            Dictionary<string, object> profiles = manifest["profiles"] as Dictionary<string, object>;
            if (profiles == null || !profiles.ContainsKey(profile))
            {
                throw new InvalidOperationException("Unknown profile: " + profile);
            }
            Dictionary<string, object> profObj = profiles[profile] as Dictionary<string, object>;
            IList filesArr = (profObj != null && profObj.ContainsKey("files")) ? (profObj["files"] as IList) : null;
            if (filesArr == null) throw new InvalidOperationException("Empty files list for profile " + profile);

            string statePath = Path.Combine(instDir, "nek0-state.json");
            Dictionary<string, object> state = LoadState(statePath);
            Dictionary<string, object> fileCache = GetOrCreateDict(state, "file_cache");
            Dictionary<string, object> appliedConfigs = GetOrCreateDict(state, "applied_configs");
            List<string> prevTracked = GetStringList(state, "tracked_files");
            List<string> newTracked = new List<string>();
            HashSet<string> syncSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int total = filesArr.Count;
            int idx = 0;
            int downloaded = 0;
            foreach (object item in filesArr)
            {
                idx++;
                int pct = 15 + (int)((idx * 75.0) / Math.Max(1, total));
                Dictionary<string, object> f = item as Dictionary<string, object>;
                if (f == null) continue;

                string relPath = GetStr(f, "path").Replace('/', Path.DirectorySeparatorChar);
                string sha = GetStr(f, "sha256").ToLowerInvariant();
                long expectedSize = GetLong(f, "size");
                string mode = GetStr(f, "mode");
                if (string.IsNullOrEmpty(mode)) mode = "sync";
                string configId = GetStr(f, "config_id");
                List<string> urls = GetUrls(f);

                string destPath = Path.Combine(instDir, relPath);
                string normRel = relPath.Replace('\\', '/');

                if (mode == "sync")
                {
                    newTracked.Add(normRel);
                    syncSet.Add(normRel);

                    bool ok = false;
                    if (File.Exists(destPath))
                    {
                        FileInfo fi = new FileInfo(destPath);
                        Dictionary<string, object> cEntry = fileCache.ContainsKey(normRel) ? (fileCache[normRel] as Dictionary<string, object>) : null;
                        if (cEntry != null && GetLong(cEntry, "size") == fi.Length && GetLong(cEntry, "mtime") == fi.LastWriteTimeUtc.Ticks && string.Equals(GetStr(cEntry, "sha256"), sha, StringComparison.OrdinalIgnoreCase))
                        {
                            ok = true;
                        }
                        else if (expectedSize <= 0 || fi.Length == expectedSize)
                        {
                            string actualSha = ComputeSha256(destPath);
                            if (string.Equals(actualSha, sha, StringComparison.OrdinalIgnoreCase))
                            {
                                ok = true;
                                fileCache[normRel] = MakeCacheEntry(fi.Length, fi.LastWriteTimeUtc.Ticks, actualSha);
                            }
                        }
                    }

                    if (!ok)
                    {
                        Report(string.Format("Downloading ({0}/{1}): {2}", idx, total, Path.GetFileName(destPath)), pct);
                        if (!dryRun)
                        {
                            DownloadVerified(urls, sha, destPath);
                            FileInfo fi2 = new FileInfo(destPath);
                            fileCache[normRel] = MakeCacheEntry(fi2.Length, fi2.LastWriteTimeUtc.Ticks, sha);
                        }
                        downloaded++;
                    }
                }
                else if (mode == "if_missing")
                {
                    if (!File.Exists(destPath))
                    {
                        Report("Applying default config: " + normRel, pct);
                        if (!dryRun) DownloadVerified(urls, sha, destPath);
                        downloaded++;
                    }
                }
                else if (mode == "once")
                {
                    string key = string.IsNullOrEmpty(configId) ? normRel : configId;
                    bool alreadyApplied = appliedConfigs.ContainsKey(key) && File.Exists(destPath);
                    if (!alreadyApplied)
                    {
                        Report("Applying managed config (" + key + "): " + normRel, pct);
                        if (!dryRun)
                        {
                            DownloadVerified(urls, sha, destPath);
                            appliedConfigs[key] = sha;
                        }
                        downloaded++;
                    }
                }
            }

            // Remove retired files previously tracked by updater (never touch user's own files)
            int removed = 0;
            foreach (string oldRel in prevTracked)
            {
                if (!syncSet.Contains(oldRel))
                {
                    string oldFull = Path.Combine(instDir, oldRel.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(oldFull))
                    {
                        Report("Removing retired file: " + oldRel, 92);
                        if (!dryRun) File.Delete(oldFull);
                        removed++;
                    }
                    fileCache.Remove(oldRel);
                }
            }

            // Update servers.dat smart-merge
            Report("Updating Multiplayer server list (Uni Direct + Outside Proxy)...", 95);
            if (!dryRun)
            {
                UpdateServersDat(instDir, endpoints);
                state["tracked_files"] = newTracked.ToArray();
                state["profile"] = profile;
                state["last_sync_utc"] = DateTime.UtcNow.ToString("o");
                File.WriteAllText(statePath, _json.Serialize(state), Utf8NoBom);
            }

            Report(string.Format("Sync complete: {0} downloaded, {1} removed, {2} checked.", downloaded, removed, total), 98);
        }

        private void UpdateServersDat(string instDir, Dictionary<string, object> endpoints)
        {
            string f06Host = GetStr(endpoints, "f06_host");
            if (string.IsNullOrEmpty(f06Host)) f06Host = "10.42.0.1";
            int f06Port = (int)GetLong(endpoints, "f06_port");
            if (f06Port <= 0) f06Port = 25565;

            string uniHost = GetStr(endpoints, "uni_host");
            if (string.IsNullOrEmpty(uniHost)) uniHost = "10.1.186.53";
            int uniPort = (int)GetLong(endpoints, "uni_port");
            if (uniPort <= 0) uniPort = 25565;

            string proxyHost = GetStr(endpoints, "proxy_host");
            if (string.IsNullOrEmpty(proxyHost)) proxyHost = "mcgraw-necessary.tun.ply.gg";
            int proxyPort = (int)GetLong(endpoints, "proxy_port");
            if (proxyPort <= 0) proxyPort = 25565;

            bool onF06 = TcpPing(f06Host, f06Port, 350) >= 0;
            string bestUniIp = onF06
                ? string.Format("{0}:{1}", f06Host, f06Port)
                : string.Format("{0}:{1}", uniHost, uniPort);
            string proxyIp = (proxyPort == 25565) ? proxyHost : string.Format("{0}:{1}", proxyHost, proxyPort);

            string serversPath = Path.Combine(instDir, "servers.dat");
            NbtCompound root = File.Exists(serversPath)
                ? NbtIo.ReadFile(serversPath)
                : new NbtCompound("");

            NbtList existingList = root.GetList("servers");
            List<NbtCompound> preserved = new List<NbtCompound>();
            if (existingList != null)
            {
                foreach (object item in existingList.Items)
                {
                    NbtCompound c = item as NbtCompound;
                    if (c == null) continue;
                    string sname = c.GetString("name");
                    if (IsManagedServerName(sname)) continue;
                    preserved.Add(c);
                }
            }

            NbtList newList = new NbtList("servers", 10);
            newList.Items.Add(MakeServerEntry("nek0 SMP — Uni Direct", bestUniIp));
            newList.Items.Add(MakeServerEntry("nek0 SMP — Outside Uni (Proxy)", proxyIp));
            foreach (NbtCompound p in preserved) newList.Items.Add(p);

            root.Set("servers", newList);
            NbtIo.WriteFile(serversPath, root);
        }

        private static bool IsManagedServerName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith("nek0 SMP")) return true;
            if (name == "nek0 Vanilla+ SMP" || name == "nek0 Vanilla+ SMP (LAN F-06)" || name == "nek0 Vanilla+ SMP (Public)") return true;
            return false;
        }

        private static NbtCompound MakeServerEntry(string name, string ip)
        {
            NbtCompound c = new NbtCompound("");
            c.SetString("name", name);
            c.SetString("ip", ip);
            c.SetByte("acceptTextures", 1);
            return c;
        }

        public static int TcpPing(string host, int port, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (TcpClient client = new TcpClient())
                {
                    IAsyncResult ar = client.BeginConnect(host, port, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(timeoutMs, false);
                    if (!ok || !client.Connected) return -1;
                    client.EndConnect(ar);
                    sw.Stop();
                    return (int)sw.ElapsedMilliseconds;
                }
            }
            catch
            {
                return -1;
            }
        }

        private string DownloadStringWithFallback(string[] urls)
        {
            Exception last = null;
            foreach (string u in urls)
            {
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        using (WebClient wc = CreateWebClient())
                        {
                            return wc.DownloadString(u);
                        }
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        if (attempt < 3) Thread.Sleep(600);
                    }
                }
            }
            throw new WebException("All URLs failed: " + (last != null ? last.Message : "unknown"), last);
        }

        private void DownloadVerified(List<string> urls, string expectedSha, string destPath)
        {
            string dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = destPath + ".tmp";

            Exception last = null;
            foreach (string u in urls)
            {
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        if (File.Exists(tmp)) File.Delete(tmp);
                        using (WebClient wc = CreateWebClient())
                        {
                            wc.DownloadFile(u, tmp);
                        }
                        if (!string.IsNullOrEmpty(expectedSha))
                        {
                            string actual = ComputeSha256(tmp);
                            if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new InvalidDataException(string.Format("SHA256 mismatch for {0}: expected {1}, got {2}", Path.GetFileName(destPath), expectedSha, actual));
                            }
                        }
                        if (File.Exists(destPath)) File.Delete(destPath);
                        File.Move(tmp, destPath);
                        return;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                        if (attempt < 3) Thread.Sleep(600);
                    }
                }
            }
            throw new IOException("Failed to download " + Path.GetFileName(destPath) + ": " + (last != null ? last.Message : "no URL"), last);
        }

        private static WebClient CreateWebClient()
        {
            WebClient wc = new TimeoutWebClient(25000);
            wc.Encoding = Encoding.UTF8;
            wc.Headers[HttpRequestHeader.UserAgent] = "nek0-updater/" + Program.UpdaterVersion;
            return wc;
        }

        private static string ComputeSha256(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private Dictionary<string, object> LoadState(string path)
        {
            if (File.Exists(path))
            {
                try
                {
                    Dictionary<string, object> d = _json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                    if (d != null) return d;
                }
                catch { }
            }
            return new Dictionary<string, object>();
        }

        private static Dictionary<string, object> GetOrCreateDict(Dictionary<string, object> parent, string key)
        {
            object v;
            if (parent.TryGetValue(key, out v) && v is Dictionary<string, object>) return (Dictionary<string, object>)v;
            Dictionary<string, object> d = new Dictionary<string, object>();
            parent[key] = d;
            return d;
        }

        private static List<string> GetStringList(Dictionary<string, object> parent, string key)
        {
            List<string> res = new List<string>();
            object v;
            if (parent.TryGetValue(key, out v) && v is IList)
            {
                foreach (object o in (IList)v)
                {
                    if (o != null) res.Add(o.ToString());
                }
            }
            return res;
        }

        private static Dictionary<string, object> MakeCacheEntry(long size, long mtimeTicks, string sha)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["size"] = size;
            d["mtime"] = mtimeTicks;
            d["sha256"] = sha;
            return d;
        }

        private static List<string> GetUrls(Dictionary<string, object> d)
        {
            List<string> res = new List<string>();
            object v;
            if (d.TryGetValue("urls", out v) && v is IList)
            {
                foreach (object o in (IList)v)
                {
                    if (o != null && !string.IsNullOrEmpty(o.ToString())) res.Add(o.ToString());
                }
            }
            if (d.TryGetValue("url", out v) && v != null && !string.IsNullOrEmpty(v.ToString()))
            {
                if (!res.Contains(v.ToString())) res.Add(v.ToString());
            }
            return res;
        }

        public static int CompareDottedVersion(string a, string b)
        {
            string[] pa = (a ?? "").Split('.');
            string[] pb = (b ?? "").Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int va = 0, vb = 0;
                if (i < pa.Length) int.TryParse(pa[i], out va);
                if (i < pb.Length) int.TryParse(pb[i], out vb);
                if (va != vb) return va < vb ? -1 : 1;
            }
            return 0;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            return (d != null && d.TryGetValue(key, out v) && v != null) ? v.ToString() : "";
        }

        private static long GetLong(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                long lv;
                if (long.TryParse(v.ToString(), out lv)) return lv;
            }
            return 0;
        }
    }

    sealed class TimeoutWebClient : WebClient
    {
        private readonly int _timeoutMs;
        public TimeoutWebClient(int timeoutMs) { _timeoutMs = timeoutMs; }
        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest req = base.GetWebRequest(address);
            if (req != null)
            {
                req.Timeout = _timeoutMs;
                HttpWebRequest httpReq = req as HttpWebRequest;
                if (httpReq != null)
                {
                    httpReq.KeepAlive = false;
                    httpReq.ReadWriteTimeout = _timeoutMs;
                    httpReq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                }
            }
            return req;
        }
    }

    sealed class NbtTag
    {
        public byte Type;
        public string Name;
        public object Value;
    }

    sealed class NbtList
    {
        public string Name;
        public byte ElementType;
        public readonly List<object> Items = new List<object>();
        public NbtList(string name, byte elemType)
        {
            Name = name;
            ElementType = elemType;
        }
    }

    sealed class NbtCompound
    {
        public string Name;
        public readonly List<NbtTag> Tags = new List<NbtTag>();
        public NbtCompound(string name) { Name = name; }

        public NbtTag Find(string name)
        {
            foreach (NbtTag t in Tags)
            {
                if (t.Name == name) return t;
            }
            return null;
        }

        public string GetString(string name)
        {
            NbtTag t = Find(name);
            return (t != null && t.Type == 8 && t.Value != null) ? t.Value.ToString() : "";
        }

        public NbtList GetList(string name)
        {
            NbtTag t = Find(name);
            return (t != null && t.Type == 9) ? (t.Value as NbtList) : null;
        }

        public void Set(string name, NbtList list)
        {
            list.Name = name;
            NbtTag existing = Find(name);
            if (existing != null)
            {
                existing.Type = 9;
                existing.Value = list;
            }
            else
            {
                NbtTag t = new NbtTag();
                t.Type = 9;
                t.Name = name;
                t.Value = list;
                Tags.Add(t);
            }
        }

        public void SetString(string name, string val)
        {
            SetSimple(8, name, val);
        }

        public void SetByte(string name, byte val)
        {
            SetSimple(1, name, val);
        }

        private void SetSimple(byte type, string name, object val)
        {
            NbtTag existing = Find(name);
            if (existing != null)
            {
                existing.Type = type;
                existing.Value = val;
            }
            else
            {
                NbtTag t = new NbtTag();
                t.Type = type;
                t.Name = name;
                t.Value = val;
                Tags.Add(t);
            }
        }
    }

    static class NbtIo
    {
        public static NbtCompound ReadFile(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            {
                int rootType = fs.ReadByte();
                if (rootType != 10) throw new InvalidDataException("Root tag is not TAG_Compound");
                string name = ReadString(fs);
                return ReadCompoundPayload(fs, name);
            }
        }

        public static void WriteFile(string path, NbtCompound root)
        {
            string tmp = path + ".tmp";
            using (FileStream fs = File.Create(tmp))
            {
                fs.WriteByte(10);
                WriteString(fs, root.Name ?? "");
                WriteCompoundPayload(fs, root);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static NbtCompound ReadCompoundPayload(Stream s, string name)
        {
            NbtCompound comp = new NbtCompound(name);
            while (true)
            {
                int t = s.ReadByte();
                if (t <= 0) break;
                string tagName = ReadString(s);
                object val = ReadPayload(s, (byte)t, tagName);
                NbtTag tag = new NbtTag();
                tag.Type = (byte)t;
                tag.Name = tagName;
                tag.Value = val;
                comp.Tags.Add(tag);
            }
            return comp;
        }

        private static object ReadPayload(Stream s, byte type, string name)
        {
            switch (type)
            {
                case 1: return (byte)ReadByteChecked(s);
                case 2: return ReadInt16(s);
                case 3: return ReadInt32(s);
                case 4: return ReadInt64(s);
                case 5: return ReadBytes(s, 4);
                case 6: return ReadBytes(s, 8);
                case 7:
                {
                    int len = ReadInt32(s);
                    return ReadBytes(s, len);
                }
                case 8: return ReadString(s);
                case 9:
                {
                    byte elemType = (byte)ReadByteChecked(s);
                    int count = ReadInt32(s);
                    NbtList list = new NbtList(name, elemType);
                    for (int i = 0; i < count; i++)
                    {
                        list.Items.Add(ReadPayload(s, elemType, ""));
                    }
                    return list;
                }
                case 10: return ReadCompoundPayload(s, name);
                case 11:
                {
                    int count = ReadInt32(s);
                    int[] arr = new int[count];
                    for (int i = 0; i < count; i++) arr[i] = ReadInt32(s);
                    return arr;
                }
                case 12:
                {
                    int count = ReadInt32(s);
                    long[] arr = new long[count];
                    for (int i = 0; i < count; i++) arr[i] = ReadInt64(s);
                    return arr;
                }
                default:
                    throw new InvalidDataException("Unsupported NBT tag type: " + type);
            }
        }

        private static void WriteCompoundPayload(Stream s, NbtCompound comp)
        {
            foreach (NbtTag t in comp.Tags)
            {
                s.WriteByte(t.Type);
                WriteString(s, t.Name ?? "");
                WritePayload(s, t.Type, t.Value);
            }
            s.WriteByte(0);
        }

        private static void WritePayload(Stream s, byte type, object val)
        {
            switch (type)
            {
                case 1: s.WriteByte((byte)val); break;
                case 2: WriteInt16(s, (short)val); break;
                case 3: WriteInt32(s, (int)val); break;
                case 4: WriteInt64(s, (long)val); break;
                case 5:
                case 6:
                {
                    byte[] b = (byte[])val;
                    s.Write(b, 0, b.Length);
                    break;
                }
                case 7:
                {
                    byte[] b = (byte[])val;
                    WriteInt32(s, b.Length);
                    s.Write(b, 0, b.Length);
                    break;
                }
                case 8: WriteString(s, val != null ? val.ToString() : ""); break;
                case 9:
                {
                    NbtList list = (NbtList)val;
                    s.WriteByte(list.ElementType);
                    WriteInt32(s, list.Items.Count);
                    foreach (object item in list.Items) WritePayload(s, list.ElementType, item);
                    break;
                }
                case 10: WriteCompoundPayload(s, (NbtCompound)val); break;
                case 11:
                {
                    int[] arr = (int[])val;
                    WriteInt32(s, arr.Length);
                    for (int i = 0; i < arr.Length; i++) WriteInt32(s, arr[i]);
                    break;
                }
                case 12:
                {
                    long[] arr = (long[])val;
                    WriteInt32(s, arr.Length);
                    for (int i = 0; i < arr.Length; i++) WriteInt64(s, arr[i]);
                    break;
                }
            }
        }

        private static int ReadByteChecked(Stream s)
        {
            int b = s.ReadByte();
            if (b < 0) throw new EndOfStreamException();
            return b;
        }

        private static byte[] ReadBytes(Stream s, int count)
        {
            byte[] buf = new byte[count];
            int off = 0;
            while (off < count)
            {
                int r = s.Read(buf, off, count - off);
                if (r <= 0) throw new EndOfStreamException();
                off += r;
            }
            return buf;
        }

        private static short ReadInt16(Stream s)
        {
            byte[] b = ReadBytes(s, 2);
            return (short)((b[0] << 8) | b[1]);
        }

        private static int ReadInt32(Stream s)
        {
            byte[] b = ReadBytes(s, 4);
            return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
        }

        private static long ReadInt64(Stream s)
        {
            byte[] b = ReadBytes(s, 8);
            long res = 0;
            for (int i = 0; i < 8; i++) res = (res << 8) | b[i];
            return res;
        }

        private static string ReadString(Stream s)
        {
            int len = (ushort)ReadInt16(s);
            if (len == 0) return "";
            return Encoding.UTF8.GetString(ReadBytes(s, len));
        }

        private static void WriteInt16(Stream s, short v)
        {
            s.WriteByte((byte)((v >> 8) & 0xFF));
            s.WriteByte((byte)(v & 0xFF));
        }

        private static void WriteInt32(Stream s, int v)
        {
            s.WriteByte((byte)((v >> 24) & 0xFF));
            s.WriteByte((byte)((v >> 16) & 0xFF));
            s.WriteByte((byte)((v >> 8) & 0xFF));
            s.WriteByte((byte)(v & 0xFF));
        }

        private static void WriteInt64(Stream s, long v)
        {
            for (int i = 7; i >= 0; i--) s.WriteByte((byte)((v >> (i * 8)) & 0xFF));
        }

        private static void WriteString(Stream s, string text)
        {
            byte[] b = Encoding.UTF8.GetBytes(text ?? "");
            WriteInt16(s, (short)b.Length);
            s.Write(b, 0, b.Length);
        }
    }
}
