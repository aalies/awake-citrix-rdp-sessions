using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CaffeineCitrix64
{
    internal static class Program
    {
        private static global::System.Threading.Mutex? _mutex;

        [STAThread]
        private static void Main()
        {
            const string mutexName = "Global\\CaffeineCitrix64_SingleInstanceMutex";
            _mutex = new global::System.Threading.Mutex(true, mutexName, out bool createdNew);

            if (!createdNew)
            {
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayAppContext());

            GC.KeepAlive(_mutex);
        }
    }

    internal sealed class TrayAppContext : ApplicationContext
    {
        private readonly NotifyIcon _trayIcon;
        private readonly Timer _timer;
        private readonly ToolStripMenuItem _toggleItem;
        private readonly ToolStripMenuItem _modeItem;
        private readonly DebugLogForm _logForm;
        private readonly string _logFilePath;

        private enum PulseMode { F15, Control, MouseMove }

        private bool _isActive = true;
        private PulseMode _pulseMode = PulseMode.Control;
        private List<string> _targetKeywords = new List<string> { "wfica", "cdviewer", "citrix", "msrdc", "remotedesktop", "desktopviewer" };

        private readonly string _configFilePath;

        private const uint ActiveInCitrixThresholdMs = 45_000;

        private const uint WM_MOUSEMOVE = 0x0200;
        private const uint WM_KEYDOWN = 0x0100;
        private const uint WM_KEYUP = 0x0101;
        private const int VK_F15 = 0x7E;
        private const int VK_CONTROL = 0x11;

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW", ExactSpelling = true)]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public TrayAppContext()
        {
            _logFilePath = Path.Combine(AppContext.BaseDirectory, "caffeine_debug.log");
            _configFilePath = Path.Combine(AppContext.BaseDirectory, "caffeine.properties");
            _logForm = new DebugLogForm();

            LoadSettings();

            _toggleItem = new ToolStripMenuItem("Pausieren", null, OnToggleActive);
            _modeItem = new ToolStripMenuItem("", null, OnToggleMode);
            UpdateModeMenuText();

            var menu = new ContextMenuStrip();
            menu.Items.Add("Debug-Log anzeigen", null, OnShowLog);
            menu.Items.Add("Jetzt sofort testen", null, OnTestNow);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_toggleItem);
            menu.Items.Add(_modeItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Beenden", null, OnExitClick);

            _trayIcon = new NotifyIcon
            {
                Icon = CreateCircleIcon(Color.LimeGreen),
                Text = "Citrix Caffeine 64-Bit: AKTIV",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.MouseClick += OnTrayMouseClick;

            _timer = new Timer
            {
                Interval = 30_000
            };
            _timer.Tick += OnTimerTick;
            _timer.Start();

            Log("Gestartet: Überspringt Refresh, wenn Citrix aktiv im Vordergrund ist und gearbeitet wird.");
        }

        private void OnTrayMouseClick(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleActive();
            }
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            OnTick(forceSend: false);
        }

        private void OnShowLog(object? sender, EventArgs e)
        {
            ShowLogWindow();
        }

        private void OnTestNow(object? sender, EventArgs e)
        {
            OnTick(forceSend: true);
        }

        private void OnToggleActive(object? sender, EventArgs e)
        {
            ToggleActive();
        }

        private void OnToggleMode(object? sender, EventArgs e)
        {
            _pulseMode = _pulseMode switch
            {
                PulseMode.F15 => PulseMode.Control,
                PulseMode.Control => PulseMode.MouseMove,
                _ => PulseMode.F15
            };
            UpdateModeMenuText();
            SaveSettings();
            Log($"Impuls-Modus gewechselt auf: {_pulseMode}");
        }

        private void UpdateModeMenuText()
        {
            _modeItem.Text = _pulseMode switch
            {
                PulseMode.Control => "Modus: Strg / Control (ohne WM_ACTIVATE)",
                PulseMode.MouseMove => "Modus: Nur Maus-Impuls (minimale Mausbewegung)",
                _ => "Modus: F15-Taste (ohne WM_ACTIVATE)"
            };
        }

        private void LoadSettings()
        {
            try
            {
                if (File.Exists(_configFilePath))
                {
                    PulseMode? configuredMode = null;
                    foreach (var line in File.ReadAllLines(_configFilePath))
                    {
                        var trimmed = line.Trim();
                        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#")) continue;
                        var parts = trimmed.Split('=', 2);
                        if (parts.Length == 2)
                        {
                            string key = parts[0].Trim().ToLowerInvariant();
                            string val = parts[1].Trim();
                            if (key == "usemousemoveonly" || key == "mousemove")
                            {
                                if (bool.TryParse(val, out bool result))
                                {
                                    _pulseMode = result ? PulseMode.MouseMove : PulseMode.F15;
                                }
                            }
                            else if (key == "mode")
                            {
                                if (val.Equals("mousemove", StringComparison.OrdinalIgnoreCase) || val.Equals("mouse", StringComparison.OrdinalIgnoreCase))
                                {
                                    configuredMode = PulseMode.MouseMove;
                                }
                                else if (val.Equals("f15", StringComparison.OrdinalIgnoreCase))
                                {
                                    configuredMode = PulseMode.F15;
                                }
                                else if (val.Equals("control", StringComparison.OrdinalIgnoreCase))
                                {
                                    configuredMode = PulseMode.Control;
                                }
                                else if (val.Equals("shift", StringComparison.OrdinalIgnoreCase))
                                {
                                    configuredMode = PulseMode.F15;
                                    Log("WARNUNG: Mode=Shift wurde wegen wiederholter Einrastfunktions-Dialoge entfernt. Verwende F15; Strg muss ausdrücklich mit Mode=Control gewählt werden.");
                                }
                                else
                                {
                                    Log($"Unbekannter Impuls-Modus '{val}'. Erlaubt: F15, Control, MouseMove.");
                                }
                            }
                            else if (key == "targetkeywords" || key == "keywords")
                            {
                                var keywords = val.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
                                if (keywords.Length > 0)
                                {
                                    _targetKeywords.Clear();
                                    foreach (var kw in keywords)
                                    {
                                        _targetKeywords.Add(kw.Trim().ToLowerInvariant());
                                    }
                                }
                            }
                        }
                    }
                    _pulseMode = configuredMode ?? _pulseMode;
                    Log($"Konfiguration geladen aus '{_configFilePath}': Mode={_pulseMode}, TargetKeywords=[{string.Join(", ", _targetKeywords)}]");
                }
                else
                {
                    Log($"Keine Konfigurationsdatei gefunden unter '{_configFilePath}'. Verwende Standardwerte (TargetKeywords=[{string.Join(", ", _targetKeywords)}], Mode=Control).");
                }
            }
            catch (Exception ex)
            {
                Log($"Fehler beim Laden der Konfiguration: {ex.Message}");
            }
        }

        private void SaveSettings()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# CaffeineCitrix64 Properties File");
                sb.AppendLine($"UseMouseMoveOnly={_pulseMode == PulseMode.MouseMove}");
                sb.AppendLine($"Mode={_pulseMode}");
                sb.AppendLine($"TargetKeywords={string.Join(",", _targetKeywords)}");
                File.WriteAllText(_configFilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Log($"Fehler beim Speichern der Konfiguration: {ex.Message}");
            }
        }

        private void OnExitClick(object? sender, EventArgs e)
        {
            ExitApp();
        }

        private static uint GetUserIdleTimeMs()
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref lii)) return 0;
            return unchecked((uint)Environment.TickCount - lii.dwTime);
        }

        private void OnTick(bool forceSend)
        {
            if (!_isActive && !forceSend) return;

            var citrixProcs = FindCitrixProcesses();
            if (citrixProcs.Count == 0)
            {
                Log("Kein laufender Citrix-Prozess (wfica / cdviewer / citrix) mit Fenster gefunden.");
                return;
            }

            uint idleMs = GetUserIdleTimeMs();
            bool isUserActive = idleMs < ActiveInCitrixThresholdMs;
            IntPtr fg = isUserActive ? GetForegroundWindow() : IntPtr.Zero;
            uint fgPid = 0;
            if (fg != IntPtr.Zero)
            {
                GetWindowThreadProcessId(fg, out fgPid);
            }

            foreach (var proc in citrixProcs)
            {
                try
                {
                    if (!forceSend && isUserActive && fgPid != 0 && fgPid == (uint)proc.Id)
                    {
                        Log($"Ziel: '{proc.ProcessName}' (PID {proc.Id}) ist im Vordergrund & Benutzereingabe erkannt -> Refresh übersprungen.");
                        continue;
                    }

                    IntPtr mainHwnd = proc.MainWindowHandle;
                    string title = GetWindowTitle(mainHwnd);
                    string className = GetWindowClass(mainHwnd);

                    Log($"Ziel: '{proc.ProcessName}' (PID {proc.Id}) | HWND 0x{mainHwnd.ToInt64():X} | Klasse '{className}' | Titel '{title}' | Mode={_pulseMode}");

                    var children = GetChildWindows(mainHwnd);
                    if (_pulseMode == PulseMode.Control)
                    {
                        bool okControl = SendSingleControlPulse(mainHwnd, children);
                        Log($" -> Einzelner Strg-Impuls: {(okControl ? "GESENDET" : $"FEHLER ({Marshal.GetLastWin32Error()})")}");
                        continue;
                    }

                    bool okMain = SendNonIntrusivePulse(mainHwnd);
                    Log($" -> Hauptfenster: {(okMain ? "GESENDET" : $"FEHLER ({Marshal.GetLastWin32Error()})")}");

                    bool isMsrdcOrRdp = proc.ProcessName.Contains("msrdc", StringComparison.OrdinalIgnoreCase) ||
                                       proc.ProcessName.Contains("remotedesktop", StringComparison.OrdinalIgnoreCase) ||
                                       proc.ProcessName.Contains("desktopviewer", StringComparison.OrdinalIgnoreCase);

                    foreach (IntPtr child in children)
                    {
                        string cClass = GetWindowClass(child);
                        string cTitle = GetWindowTitle(child);

                        if (isMsrdcOrRdp && (
                            cClass.Equals("IHWindowClass", StringComparison.OrdinalIgnoreCase) ||
                            cClass.Equals("OPWindowClass", StringComparison.OrdinalIgnoreCase) ||
                            cClass.Equals("OPContainerClass", StringComparison.OrdinalIgnoreCase) ||
                            cTitle.Contains("Input Capture", StringComparison.OrdinalIgnoreCase) ||
                            cTitle.Contains("Output Painter", StringComparison.OrdinalIgnoreCase)))
                        {
                            Log($" -> Kindfenster 0x{child.ToInt64():X} ['{cClass}' / '{cTitle}']: ÜBERSPRUNGEN (verhindert Sound/Beeps)");
                            continue;
                        }

                        bool okChild = SendNonIntrusivePulse(child);
                        Log($" -> Kindfenster 0x{child.ToInt64():X} ['{cClass}' / '{cTitle}']: {(okChild ? "GESENDET" : $"FEHLER ({Marshal.GetLastWin32Error()})")}");
                    }
                }
                catch (Exception ex)
                {
                    Log($"Fehler bei PID {proc.Id}: {ex.Message}");
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        private bool SendSingleControlPulse(IntPtr mainHwnd, List<IntPtr> children)
        {
            IntPtr target = children.Find(child =>
                GetWindowClass(child).Equals("CtxICADisp", StringComparison.OrdinalIgnoreCase));
            if (target == IntPtr.Zero)
            {
                target = mainHwnd;
                Log(" -> Kein CtxICADisp gefunden: Strg nur an das Hauptfenster, keine Kindfenster.");
            }
            else
            {
                Log(" -> Strg nur an CtxICADisp, nicht an Hauptfenster oder weitere Kindfenster.");
            }

            Log($" -> Strg-Ziel: HWND 0x{target.ToInt64():X} | Klasse '{GetWindowClass(target)}'");
            return SendNonIntrusivePulse(target);
        }

        private bool SendNonIntrusivePulse(IntPtr hWnd)
        {
            if (_pulseMode == PulseMode.MouseMove)
            {
                IntPtr lParam = (IntPtr)((1 << 16) | 1);
                return PostMessage(hWnd, WM_MOUSEMOVE, IntPtr.Zero, lParam);
            }
            else
            {
                int virtualKey = _pulseMode == PulseMode.Control ? VK_CONTROL : VK_F15;
                uint scanCode = MapVirtualKey((uint)virtualKey, 0); // MAPVK_VK_TO_VSC
                if (scanCode == 0)
                {
                    throw new InvalidOperationException($"Für Modus {_pulseMode} konnte kein Scancode ermittelt werden.");
                }

                uint keyDownLParam = (scanCode << 16) | 1u;
                bool down = PostMessage(hWnd, WM_KEYDOWN, (IntPtr)virtualKey, (IntPtr)(long)keyDownLParam);
                System.Threading.Thread.Sleep(20);
                bool up = PostMessage(hWnd, WM_KEYUP, (IntPtr)virtualKey, (IntPtr)(long)(keyDownLParam | 0xC0000000u));
                return down && up;
            }
        }

        private List<Process> FindCitrixProcesses()
        {
            var result = new List<Process>();
            int currentPid = Environment.ProcessId;
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id == currentPid)
                    {
                        proc.Dispose();
                        continue;
                    }

                    string name = proc.ProcessName.ToLowerInvariant();
                    bool matches = false;
                    foreach (var kw in _targetKeywords)
                    {
                        if (name.Contains(kw))
                        {
                            matches = true;
                            break;
                        }
                    }

                    if (matches && proc.MainWindowHandle != IntPtr.Zero)
                    {
                        result.Add(proc);
                    }
                    else
                    {
                        proc.Dispose();
                    }
                }
                catch
                {
                    proc.Dispose();
                }
            }
            return result;
        }

        private static List<IntPtr> GetChildWindows(IntPtr parent)
        {
            var list = new List<IntPtr>();
            EnumChildWindows(parent, (hWnd, _) =>
            {
                if (IsWindowVisible(hWnd)) list.Add(hWnd);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        private static string GetWindowTitle(IntPtr hWnd)
        {
            var sb = new StringBuilder(256);
            GetWindowText(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        private static string GetWindowClass(IntPtr hWnd)
        {
            var sb = new StringBuilder(256);
            GetClassName(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        private void ShowLogWindow()
        {
            if (!_logForm.Visible) _logForm.Show();
            _logForm.BringToFront();
        }

        private void ToggleActive()
        {
            _isActive = !_isActive;
            _toggleItem.Text = _isActive ? "Pausieren" : "Aktivieren";
            _trayIcon.Icon = CreateCircleIcon(_isActive ? Color.LimeGreen : Color.Gray);
            _trayIcon.Text = _isActive ? "Citrix Caffeine 64-Bit: AKTIV" : "Citrix Caffeine 64-Bit: PAUSIERT";
            Log(_isActive ? "Status: AKTIVIERT" : "Status: PAUSIERT");
        }

        private void Log(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            _logForm.AppendLine(line);
            try { File.AppendAllText(_logFilePath, line + Environment.NewLine, Encoding.UTF8); } catch { }
        }

        private static Icon CreateCircleIcon(Color color)
        {
            using var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush, 2, 2, 12, 12);
            IntPtr hIcon = bmp.GetHicon();
            Icon cloned = (Icon)Icon.FromHandle(hIcon).Clone();
            DestroyIcon(hIcon);
            return cloned;
        }

        private void ExitApp()
        {
            _timer.Stop();
            _timer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _logForm.Close();
            Application.Exit();
        }
    }

    internal sealed class DebugLogForm : Form
    {
        private readonly TextBox _textBox;

        public DebugLogForm()
        {
            Text = "Caffeine – Debug-Log";
            Size = new Size(780, 420);
            StartPosition = FormStartPosition.CenterScreen;

            _textBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.5f),
                BackColor = Color.FromArgb(24, 24, 24),
                ForeColor = Color.LightGreen
            };

            var clearBtn = new Button
            {
                Text = "Log leeren",
                Dock = DockStyle.Bottom,
                Height = 30
            };
            clearBtn.Click += OnClearClick;

            Controls.Add(_textBox);
            Controls.Add(clearBtn);

            FormClosing += OnFormClosing;
        }

        private void OnClearClick(object? sender, EventArgs e)
        {
            _textBox.Clear();
        }

        private void OnFormClosing(object? sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        }

        public void AppendLine(string line)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLine), line);
                return;
            }
            _textBox.AppendText(line + Environment.NewLine);
        }
    }
}