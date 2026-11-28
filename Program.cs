using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace BatteryTray
{
    internal static class Program
    {
        private static Mutex _singleInstanceMutex;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            SetProcessDPIAware();
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    string logPath = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "WirelessBatteryTray", "crash.log");
                    System.IO.File.WriteAllText(logPath, e.ExceptionObject.ToString());
                }
                catch { }
            };

            string installDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WirelessBatteryTray");
            string installedExe = System.IO.Path.Combine(installDir, "BatteryTray.exe");
            string currentExe = Application.ExecutablePath;

            if (!string.Equals(currentExe, installedExe, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    System.IO.Directory.CreateDirectory(installDir);
                    if (System.IO.File.Exists(installedExe))
                    {
                        foreach (var p in System.Diagnostics.Process.GetProcessesByName("BatteryTray"))
                        {
                            try
                            {
                                if (p.Id != System.Diagnostics.Process.GetCurrentProcess().Id)
                                {
                                    p.Kill();
                                    p.WaitForExit(1500);
                                }
                            }
                            catch { }
                        }
                    }
                    System.IO.File.Copy(currentExe, installedExe, true);
                    System.Diagnostics.Process.Start(installedExe);
                    return;
                }
                catch { }
            }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "Antigravity_WirelessBatteryTray_Mutex", out createdNew);
            if (!createdNew)
            {
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) =>
            {
                try
                {
                    string logPath = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "WirelessBatteryTray", "crash.log");
                    System.IO.File.WriteAllText(logPath, e.Exception.ToString());
                }
                catch { }
            };
            Application.Run(new TaskbarBatteryApp());
        }
    }

    internal sealed class DeviceBatteryState
    {
        public string Name;
        public int? Percent;
        public bool IsCharging;
        public bool IsAsleep;
        public bool IsConnected;
        public bool LowNotified;
        public bool HasFreshReading;
        public bool InferredCharging;
        public int MissCount;
        public string Source;

        public DeviceBatteryState Clone()
        {
            return (DeviceBatteryState)MemberwiseClone();
        }

        public void CopyFrom(DeviceBatteryState src)
        {
            Name = src.Name;
            Percent = src.Percent;
            IsCharging = src.IsCharging;
            IsAsleep = src.IsAsleep;
            IsConnected = src.IsConnected;
            LowNotified = src.LowNotified;
            HasFreshReading = src.HasFreshReading;
            InferredCharging = src.InferredCharging;
            MissCount = src.MissCount;
            Source = src.Source;
        }
    }

    internal sealed class LayeredTaskbarWidget : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_LAYERED = 0x00080000;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;
        private const int ULW_ALPHA = 0x02;
        private const int WM_DEVICECHANGE = 0x0219;

        public event Action DeviceChanged;

        public LayeredTaskbarWidget()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(112, 26);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DEVICECHANGE)
            {
                var handler = DeviceChanged;
                if (handler != null) handler();
            }
            base.WndProc(ref m);
        }

        public void SetBitmap(Bitmap bitmap)
        {
            if (IsDisposed || !IsHandleCreated) return;

            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

                var size = new SIZE { cx = bitmap.Width, cy = bitmap.Height };
                var pointSource = new POINT { x = 0, y = 0 };
                var topPos = new POINT { x = Left, y = Top };
                var blend = new BLENDFUNCTION
                {
                    BlendOp = AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = AC_SRC_ALPHA
                };

                UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, memDc, ref pointSource, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    SelectObject(memDc, oldBitmap);
                    DeleteObject(hBitmap);
                }
                DeleteDC(memDc);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);
    }

    internal sealed class TaskbarBatteryApp : ApplicationContext
    {
        private const string AppName = "WirelessBatteryTray";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StateKeyPath = @"Software\WirelessBatteryTray";
        private const int PollIntervalMs = 3000;
        private const int RetryUntilReadyMs = 3000;
        private const int PositionCheckMs = 250;
        private const int LowBatteryThreshold = 20;

        private readonly LayeredTaskbarWidget _widget;
        private readonly NotifyIcon _kbTray;
        private readonly NotifyIcon _mouseTray;
        private readonly NotifyIcon _headsetTray;
        private readonly ToolTip _toolTip;
        private readonly ToolStripMenuItem _kbItem;
        private readonly ToolStripMenuItem _mouseItem;
        private readonly ToolStripMenuItem _headsetItem;
        private readonly ToolStripMenuItem _startupItem;
        private readonly ToolStripMenuItem _notifyLowItem;
        private readonly ToolStripMenuItem _hideOverflowItem;
        private readonly ToolStripMenuItem _detachItem;
        private readonly ContextMenuStrip _menu;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _restoreTimer;

        private readonly DeviceBatteryState _kbState = new DeviceBatteryState { Name = "Клавиатура" };
        private readonly DeviceBatteryState _mouseState = new DeviceBatteryState { Name = "Мышь" };
        private readonly DeviceBatteryState _headsetState = new DeviceBatteryState { Name = "Наушники" };

        private Icon _kbIconHandle;
        private Icon _mouseIconHandle;
        private Icon _headsetIconHandle;
        private IntPtr _winEventHook = IntPtr.Zero;
        private WinEventDelegate _winEventProc;
        private DateTime _lastBtPollUtc = DateTime.MinValue;
        private string _lastRenderKey;
        private int _isPolling;
        private bool _keepMenuOpen;
        private bool _notifyLow = true;
        private bool _hideInOverflow;
        private bool _isHovered;
        private bool _isDetached;
        private bool _isDragging;
        private bool _wasDragged;
        private int _dragStartScreenX;
        private int _dragStartScreenY;
        private int _dragStartWidgetX;
        private int _dragStartWidgetY;
        private int? _customX;
        private int? _customY;

        public TaskbarBatteryApp()
        {
            LoadCachedLevels();

            if (!IsStartupConfigured())
            {
                MarkStartupConfigured();
                SetStartupEnabled(true);
            }
            else if (IsStartupEnabled())
            {
                SetStartupEnabled(true);
            }

            _kbItem = new ToolStripMenuItem("Клавиатура: ...") { Enabled = false };
            _mouseItem = new ToolStripMenuItem("Мышь: ...") { Enabled = false };
            _headsetItem = new ToolStripMenuItem("Наушники: ...") { Enabled = false, Visible = false };

            var refreshItem = new ToolStripMenuItem("Обновить", null, (s, e) => TriggerPoll(true));

            _notifyLowItem = new ToolStripMenuItem("Уведомлять при < 20%")
            {
                Checked = _notifyLow,
                CheckOnClick = true
            };
            _notifyLowItem.CheckedChanged += (s, e) =>
            {
                _notifyLow = _notifyLowItem.Checked;
                SaveBoolSetting("NotifyLow", _notifyLow);
            };
            _notifyLowItem.MouseDown += (s, e) => _keepMenuOpen = true;

            _startupItem = new ToolStripMenuItem("Автозапуск с Windows")
            {
                Checked = IsStartupEnabled(),
                CheckOnClick = true
            };
            _startupItem.CheckedChanged += (s, e) =>
            {
                MarkStartupConfigured();
                SetStartupEnabled(_startupItem.Checked);
            };
            _startupItem.MouseDown += (s, e) => _keepMenuOpen = true;

            _hideOverflowItem = new ToolStripMenuItem("Скрыть в трей (^)")
            {
                Checked = _hideInOverflow,
                CheckOnClick = true
            };
            _hideOverflowItem.CheckedChanged += (s, e) =>
            {
                _hideInOverflow = _hideOverflowItem.Checked;
                SaveBoolSetting("HideInOverflow", _hideInOverflow);
                ApplyMode();
            };
            _hideOverflowItem.MouseDown += (s, e) => _keepMenuOpen = true;

            _detachItem = new ToolStripMenuItem("Открепить")
            {
                Checked = _isDetached,
                CheckOnClick = true
            };
            _detachItem.CheckedChanged += (s, e) =>
            {
                _isDetached = _detachItem.Checked;
                SaveDetachState();
                RenderWidget();
            };
            _detachItem.MouseDown += (s, e) => _keepMenuOpen = true;

            var resetPosItem = new ToolStripMenuItem("Сбросить позицию", null, (s, e) =>
            {
                _isDetached = false;
                _detachItem.Checked = false;
                _customX = null;
                _customY = null;
                SaveDetachState();
                PositionWidget();
                RenderWidget();
            });

            var diagItem = new ToolStripMenuItem("Диагностика устройств", null, (s, e) => ShowDiagnostics());
            var submitDevItem = new ToolStripMenuItem("Отправить устройство в базу", null, (s, e) => SubmitDeviceToGitHub());
            var uninstallItem = new ToolStripMenuItem("Удалить утилиту", null, (s, e) => UninstallApp());
            var exitItem = new ToolStripMenuItem("Выход", null, (s, e) => ExitApp());

            var settingsMenu = new ToolStripMenuItem("Настройки");
            settingsMenu.DropDownItems.Add(_notifyLowItem);
            settingsMenu.DropDownItems.Add(_startupItem);
            settingsMenu.DropDownItems.Add(resetPosItem);
            settingsMenu.DropDownItems.Add(diagItem);
            settingsMenu.DropDownItems.Add(submitDevItem);
            settingsMenu.DropDownItems.Add(new ToolStripSeparator());
            settingsMenu.DropDownItems.Add(uninstallItem);

            _menu = new ContextMenuStrip
            {
                Renderer = new Win11MenuRenderer(),
                ShowImageMargin = true,
                ShowCheckMargin = true,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                Padding = new Padding(3)
            };
            _menu.HandleCreated += (s, e) => ApplyWin11MenuCorners(_menu.Handle);
            _menu.Opening += (s, e) =>
            {
                _keepMenuOpen = false;
                _menu.Renderer = new Win11MenuRenderer();
                ApplyWin11MenuCorners(_menu.Handle);
                ApplyWin11MenuCorners(settingsMenu.DropDown.Handle);
            };
            _menu.Closing += (s, e) =>
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && _keepMenuOpen)
                {
                    e.Cancel = true;
                    _keepMenuOpen = false;
                }
            };
            settingsMenu.DropDown.Closing += (s, e) =>
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && _keepMenuOpen)
                {
                    e.Cancel = true;
                    _keepMenuOpen = false;
                }
            };
            _menu.Opened += (s, e) =>
            {
                SetForegroundWindow(_menu.Handle);
            };
            _menu.Items.Add(_kbItem);
            _menu.Items.Add(_mouseItem);
            _menu.Items.Add(_headsetItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(refreshItem);
            _menu.Items.Add(_detachItem);
            _menu.Items.Add(_hideOverflowItem);
            _menu.Items.Add(settingsMenu);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(exitItem);

            _widget = new LayeredTaskbarWidget();
            _widget.ContextMenuStrip = _menu;
            _widget.DeviceChanged += () =>
            {
                HidReader.InvalidateCaches();
                HidReader.SyncRemoteDbAsync();
                _lastBtPollUtc = DateTime.MinValue;
                TriggerPoll(true);
            };
            _widget.MouseEnter += (s, e) => { _isHovered = true; RenderWidget(); };
            _widget.MouseLeave += (s, e) => { _isHovered = false; RenderWidget(); };
            _widget.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && _isDetached)
                {
                    _isDragging = true;
                    _wasDragged = false;
                    _dragStartScreenX = Control.MousePosition.X;
                    _dragStartScreenY = Control.MousePosition.Y;
                    _dragStartWidgetX = _widget.Left;
                    _dragStartWidgetY = _widget.Top;
                }
            };
            _widget.MouseMove += (s, e) =>
            {
                if (_isDragging && _isDetached)
                {
                    int dx = Control.MousePosition.X - _dragStartScreenX;
                    int dy = Control.MousePosition.Y - _dragStartScreenY;
                    if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)
                    {
                        _wasDragged = true;
                        Rectangle vs = SystemInformation.VirtualScreen;
                        int newX = Math.Max(vs.Left, Math.Min(vs.Right - _widget.Width, _dragStartWidgetX + dx));
                        int newY = Math.Max(vs.Top, Math.Min(vs.Bottom - _widget.Height, _dragStartWidgetY + dy));
                        _customX = newX;
                        _customY = newY;
                        _widget.Location = new Point(newX, newY);
                    }
                }
            };
            _widget.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (_isDragging && _wasDragged)
                    {
                        _isDragging = false;
                        SaveDetachState();
                    }
                    else
                    {
                        _isDragging = false;
                        TriggerPoll(true);
                    }
                }
            };

            _toolTip = new ToolTip
            {
                InitialDelay = 450,
                ReshowDelay = 150,
                AutoPopDelay = 4000
            };

            _kbTray = new NotifyIcon
            {
                ContextMenuStrip = _menu,
                Visible = _hideInOverflow,
                Text = "Клавиатура: проверка..."
            };
            _kbTray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TriggerPoll(true); };

            _mouseTray = new NotifyIcon
            {
                ContextMenuStrip = _menu,
                Visible = _hideInOverflow,
                Text = "Мышь: проверка..."
            };
            _mouseTray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TriggerPoll(true); };

            _headsetTray = new NotifyIcon
            {
                ContextMenuStrip = _menu,
                Visible = false,
                Text = "Наушники: проверка..."
            };
            _headsetTray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TriggerPoll(true); };

            _restoreTimer = new System.Windows.Forms.Timer { Interval = 120 };
            _restoreTimer.Tick += (s, e) => PositionWidget();

            ApplyMode();
            UpdateUi();
            KeepTrayInOverflow();

            _pollTimer = new System.Windows.Forms.Timer { Interval = RetryUntilReadyMs };
            _pollTimer.Tick += (s, e) => TriggerPoll(false);
            _pollTimer.Start();

            _winEventProc = OnWinEvent;
            _winEventHook = SetWinEventHook(0x0003, 0x800B, IntPtr.Zero, _winEventProc, 0, 0, 0x0000);
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            HidReader.SyncRemoteDbAsync();
            TriggerPoll(true);
        }

        private int _lastLocationEventTick;

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (_widget.IsDisposed) return;
            if (_widget.InvokeRequired)
            {
                try { _widget.BeginInvoke((Action)(() => { PositionWidget(); RenderWidget(); })); } catch { }
            }
            else
            {
                PositionWidget();
                RenderWidget();
            }
        }

        private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (eventType == 0x800B)
            {
                if (idObject != 0 || hwnd != GetForegroundWindow()) return;
                int now = Environment.TickCount;
                if (unchecked(now - _lastLocationEventTick) < 30) return;
                _lastLocationEventTick = now;
                try { PositionWidget(); } catch { }
                return;
            }
            if (eventType == 0x0003 || eventType == 0x0006 || eventType == 0x0007 ||
                eventType == 0x000B || eventType == 0x0016 || eventType == 0x0017)
            {
                try { PositionWidget(); } catch { }
            }
        }

        private static void KeepTrayInOverflow()
        {
            Task.Run(() =>
            {
                Thread.Sleep(1500);
                try
                {
                    using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", false))
                    {
                        if (root == null) return;
                        foreach (string subName in root.GetSubKeyNames())
                        {
                            using (var sub = root.OpenSubKey(subName, true))
                            {
                                if (sub == null) continue;
                                string exePath = sub.GetValue("ExecutablePath") as string;
                                if (!string.IsNullOrEmpty(exePath) &&
                                    exePath.EndsWith("BatteryTray.exe", StringComparison.OrdinalIgnoreCase))
                                {
                                    sub.SetValue("IsPromoted", 0, RegistryValueKind.DWord);
                                }
                            }
                        }
                    }
                }
                catch { }
            });
        }

        private void ApplyMode()
        {
            bool showKb = _kbState.IsConnected || (!_mouseState.IsConnected && !_headsetState.IsConnected);
            bool showMouse = _mouseState.IsConnected || (!_kbState.IsConnected && !_headsetState.IsConnected);
            bool showHeadset = _headsetState.IsConnected;

            if (_hideInOverflow)
            {
                _widget.Hide();
                _kbTray.Visible = showKb;
                _mouseTray.Visible = showMouse;
                _headsetTray.Visible = showHeadset;
                KeepTrayInOverflow();
            }
            else
            {
                _kbTray.Visible = false;
                _mouseTray.Visible = false;
                _headsetTray.Visible = false;
                PositionWidget();
                _widget.Show();
                RenderWidget();
            }
        }

        private float GetUiScale()
        {
            Rectangle bounds = Screen.PrimaryScreen.Bounds;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int tbThickness = GetTaskbarThickness(bounds, wa);
            float scale = tbThickness / 48f;
            if (scale < 0.72f) scale = 0.72f;
            if (scale > 1.85f) scale = 1.85f;
            return scale;
        }

        private static int GetTaskbarThickness(Rectangle bounds, Rectangle wa)
        {
            if (bounds.Bottom > wa.Bottom) return bounds.Bottom - wa.Bottom; // снизу
            if (wa.Top > bounds.Top) return wa.Top - bounds.Top;             // сверху
            if (wa.Left > bounds.Left) return wa.Left - bounds.Left;         // слева
            if (bounds.Right > wa.Right) return bounds.Right - wa.Right;     // справа
            return 48;
        }

        private void PositionWidget()
        {
            if (_menu.Visible)
            {
                IntPtr fg = GetForegroundWindow();
                uint fgPid;
                GetWindowThreadProcessId(fg, out fgPid);
                if (fg != IntPtr.Zero && fgPid != (uint)System.Diagnostics.Process.GetCurrentProcess().Id)
                {
                    _menu.Close();
                }
            }

            if (_widget.IsDisposed || _hideInOverflow || _isDragging) return;

            if (IsSystemPopupOpen() || (!_isDetached && IsForegroundFullscreen()))
            {
                if (_widget.Visible) _widget.Hide();
                if (_restoreTimer != null && !_restoreTimer.Enabled) _restoreTimer.Start();
                return;
            }
            if (_restoreTimer != null && _restoreTimer.Enabled) _restoreTimer.Stop();
            if (!_widget.Visible)
            {
                _widget.Show();
                RenderWidget();
            }

            Rectangle bounds = Screen.PrimaryScreen.Bounds;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            float scale = GetUiScale();

            bool showKb = _kbState.IsConnected;
            bool showMouse = _mouseState.IsConnected;
            bool showHeadset = _headsetState.IsConnected;
            if (!showKb && !showMouse && !showHeadset) { showKb = true; showMouse = true; }

            float baseW = 0f;
            if (showKb) baseW += 62f;
            if (showMouse) baseW += 54f;
            if (showHeadset) baseW += 56f;
            int targetW = (int)Math.Round(baseW * scale);
            int tbThickness = GetTaskbarThickness(bounds, wa);
            int targetH = Math.Min(Math.Max(20, tbThickness - 4), (int)Math.Round(26 * scale));
            if (_widget.Width != targetW || _widget.Height != targetH)
            {
                _widget.Size = new Size(targetW, targetH);
            }

            int x;
            int y;
            if (_customX.HasValue && _customY.HasValue)
            {
                Rectangle vs = SystemInformation.VirtualScreen;
                x = Math.Max(vs.Left, Math.Min(vs.Right - targetW, _customX.Value));
                y = Math.Max(vs.Top, Math.Min(vs.Bottom - targetH, _customY.Value));
            }
            else if (wa.Top > bounds.Top)
            {
                // Панель сверху
                x = ResolveTaskbarRightX(bounds, targetW, scale);
                y = bounds.Top + Math.Max(0, (tbThickness - targetH) / 2);
            }
            else if (wa.Left > bounds.Left)
            {
                // Панель слева
                x = bounds.Left + Math.Max(0, (tbThickness - targetW) / 2);
                y = bounds.Bottom - targetH - (int)Math.Round(120 * scale);
            }
            else if (bounds.Right > wa.Right)
            {
                // Панель справа
                x = wa.Right + Math.Max(0, (tbThickness - targetW) / 2);
                y = bounds.Bottom - targetH - (int)Math.Round(120 * scale);
            }
            else
            {
                // Стандартная панель снизу
                int tbTop = wa.Bottom < bounds.Bottom ? wa.Bottom : (bounds.Bottom - tbThickness);
                x = ResolveTaskbarRightX(bounds, targetW, scale);
                y = tbTop + Math.Max(0, (tbThickness - targetH) / 2);
            }

            if ((GetWindowLong(_widget.Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0)
            {
                SetWindowPos(_widget.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            SetWindowPos(_widget.Handle, HWND_TOPMOST, x, y, targetW, targetH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        private IntPtr _lastFgHwnd = IntPtr.Zero;
        private string _lastFgProcName = "";

        private bool IsForegroundFullscreen()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _widget.Handle || fg == _menu.Handle) return false;

            IntPtr shell = FindWindow("Shell_TrayWnd", null);
            IntPtr desktop = GetDesktopWindow();
            IntPtr progman = FindWindow("Progman", null);
            if (fg == shell || fg == desktop || fg == progman) return false;

            string pname;
            if (fg == _lastFgHwnd)
            {
                pname = _lastFgProcName;
            }
            else
            {
                pname = "";
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                if (pid != 0)
                {
                    if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return false;
                    try
                    {
                        using (var proc = System.Diagnostics.Process.GetProcessById((int)pid))
                        {
                            pname = proc.ProcessName.ToLowerInvariant();
                        }
                    }
                    catch { }
                }
                _lastFgHwnd = fg;
                _lastFgProcName = pname;
            }

            if (pname == "explorer" ||
                pname == "startmenuexperiencehost" ||
                pname == "searchhost" ||
                pname == "searchapp" ||
                pname == "shellexperiencehost" ||
                pname == "lockapp" ||
                pname == "startallbackcfg")
            {
                return false;
            }

            RECT r;
            if (!GetWindowRect(fg, out r)) return false;
            Rectangle scr = Screen.FromHandle(fg).Bounds;
            return r.Left <= scr.Left && r.Top <= scr.Top && r.Right >= scr.Right && r.Bottom >= scr.Bottom;
        }

        private bool IsSystemPopupOpen()
        {
            if (_menu.Visible) return false;
            IntPtr h1 = FindWindow("#32768", null);
            if (h1 != IntPtr.Zero && IsWindowVisible(h1)) return true;
            IntPtr h2 = FindWindow("Xaml_WindowedPopupClass", null);
            if (h2 != IntPtr.Zero && IsWindowVisible(h2)) return true;
            return false;
        }

        private static int ResolveTaskbarRightX(Rectangle bounds, int widgetW, float scale)
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero)
            {
                IntPtr trayNotify = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
                RECT tnRect;
                if (trayNotify != IntPtr.Zero && GetWindowRect(trayNotify, out tnRect) && tnRect.Left > bounds.Left + widgetW)
                {
                    return tnRect.Left - widgetW - (int)Math.Round(8 * scale);
                }
            }
            return bounds.Right - widgetW - (int)Math.Round(248 * scale);
        }

        private void TriggerPoll(bool forceBt)
        {
            if (Interlocked.CompareExchange(ref _isPolling, 1, 0) != 0)
            {
                return;
            }

            bool pollBt = forceBt || (DateTime.UtcNow - _lastBtPollUtc).TotalSeconds >= 30;
            if (pollBt) _lastBtPollUtc = DateTime.UtcNow;

            DeviceBatteryState kbSnap = _kbState.Clone();
            DeviceBatteryState mouseSnap = _mouseState.Clone();
            DeviceBatteryState headsetSnap = _headsetState.Clone();

            Task.Run(() =>
            {
                try
                {
                    HidReader.PollCompxKeyboard(kbSnap);
                    HidReader.PollMchoseMouse(mouseSnap);
                    HidReader.PollAutoDiscovered(kbSnap, mouseSnap, headsetSnap);
                    if (pollBt)
                    {
                        HidReader.PollBluetoothDevices(kbSnap, mouseSnap, headsetSnap);
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _isPolling, 0);
                }
            }).ContinueWith(_ =>
            {
                if (!_widget.IsDisposed)
                {
                    try
                    {
                        _kbState.CopyFrom(kbSnap);
                        _mouseState.CopyFrom(mouseSnap);
                        _headsetState.CopyFrom(headsetSnap);
                        SaveCachedLevels();
                        UpdateUi();
                        CheckLowBattery(_kbState);
                        CheckLowBattery(_mouseState);
                        CheckLowBattery(_headsetState);

                        bool bothReady = _kbState.HasFreshReading && _mouseState.HasFreshReading;
                        int targetInterval = bothReady ? PollIntervalMs : RetryUntilReadyMs;
                        if (_pollTimer.Interval != targetInterval)
                        {
                            _pollTimer.Interval = targetInterval;
                        }
                    }
                    catch { }
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void CheckLowBattery(DeviceBatteryState state)
        {
            if (!_notifyLow || !state.Percent.HasValue || state.IsCharging)
            {
                return;
            }
            if (state.Percent.Value <= LowBatteryThreshold)
            {
                if (!state.LowNotified)
                {
                    state.LowNotified = true;
                    NotifyIcon targetTray = _kbTray.Visible ? _kbTray : (_mouseTray.Visible ? _mouseTray : (_headsetTray.Visible ? _headsetTray : null));
                    bool tempShown = false;
                    if (targetTray == null)
                    {
                        _kbTray.Visible = true;
                        targetTray = _kbTray;
                        tempShown = true;
                    }
                    targetTray.ShowBalloonTip(
                        5000,
                        "Низкий заряд",
                        string.Format("{0}: осталось {1}%", state.Name, state.Percent.Value),
                        ToolTipIcon.Warning);
                    if (tempShown)
                    {
                        var hideTimer = new System.Windows.Forms.Timer { Interval = 6000 };
                        hideTimer.Tick += (s, e) =>
                        {
                            hideTimer.Stop();
                            hideTimer.Dispose();
                            if (!_hideInOverflow)
                            {
                                _kbTray.Visible = false;
                            }
                        };
                        hideTimer.Start();
                    }
                }
            }
            else if (state.Percent.Value > LowBatteryThreshold + 5)
            {
                state.LowNotified = false;
            }
        }

        private void UpdateUi()
        {
            bool showKb = _kbState.IsConnected;
            bool showMouse = _mouseState.IsConnected;
            bool showHeadset = _headsetState.IsConnected;
            if (!showKb && !showMouse && !showHeadset) { showKb = true; showMouse = true; }

            string kbText = FormatState(_kbState);
            string mouseText = FormatState(_mouseState);
            string headsetText = FormatState(_headsetState);

            _kbItem.Visible = showKb;
            _mouseItem.Visible = showMouse;
            _headsetItem.Visible = showHeadset;
            _kbItem.Text = _kbState.Name + ": " + kbText;
            _mouseItem.Text = _mouseState.Name + ": " + mouseText;
            _headsetItem.Text = _headsetState.Name + ": " + headsetText;

            if (_hideInOverflow)
            {
                _kbTray.Visible = showKb;
                _mouseTray.Visible = showMouse;
                _headsetTray.Visible = showHeadset;

                if (showKb)
                {
                    string kbTip = _kbState.Name + ": " + kbText;
                    if (kbTip.Length > 63) kbTip = kbTip.Substring(0, 63);
                    _kbTray.Text = kbTip;
                    UpdateTrayIcon(ref _kbIconHandle, _kbTray, RenderNativeTrayIcon("K", _kbState));
                }

                if (showMouse)
                {
                    string msTip = _mouseState.Name + ": " + mouseText;
                    if (msTip.Length > 63) msTip = msTip.Substring(0, 63);
                    _mouseTray.Text = msTip;
                    UpdateTrayIcon(ref _mouseIconHandle, _mouseTray, RenderNativeTrayIcon("M", _mouseState));
                }

                if (showHeadset)
                {
                    string hsTip = _headsetState.Name + ": " + headsetText;
                    if (hsTip.Length > 63) hsTip = hsTip.Substring(0, 63);
                    _headsetTray.Text = hsTip;
                    UpdateTrayIcon(ref _headsetIconHandle, _headsetTray, RenderNativeTrayIcon("H", _headsetState));
                }
            }
            else
            {
                var lines = new System.Collections.Generic.List<string>();
                if (showKb) lines.Add("Клавиатура: " + kbText);
                if (showMouse) lines.Add("Мышь: " + mouseText);
                if (showHeadset) lines.Add("Наушники: " + headsetText);
                _toolTip.SetToolTip(_widget, string.Join("\n", lines.ToArray()));
                PositionWidget();
                RenderWidget();
            }
        }

        private static void UpdateTrayIcon(ref Icon holder, NotifyIcon tray, Icon newIcon)
        {
            tray.Icon = newIcon;
            if (holder != null)
            {
                IntPtr oldH = holder.Handle;
                holder.Dispose();
                DestroyIcon(oldH);
            }
            holder = newIcon;
        }

        private static string FormatState(DeviceBatteryState state)
        {
            if (!state.IsConnected && !state.Percent.HasValue)
            {
                return "не найдено";
            }
            if (!state.Percent.HasValue)
            {
                return state.IsAsleep ? "сон" : "нет данных";
            }
            string suffix = state.IsCharging ? " (зарядка)" : (state.IsAsleep ? " (сон)" : "");
            return state.Percent.Value + "%" + suffix;
        }

        private static Icon RenderNativeTrayIcon(string letter, DeviceBatteryState state)
        {
            bool lightTheme = IsTaskbarLightTheme();
            Color accent = GetLevelColor(state, lightTheme);
            Color numColor = lightTheme ? Color.FromArgb(20, 22, 28) : Color.FromArgb(255, 255, 255);

            using (var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                using (var letterFont = new Font("Segoe UI", 11.5f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var letterBrush = new SolidBrush(accent))
                using (var sfLetter = new StringFormat(StringFormat.GenericTypographic))
                {
                    sfLetter.Alignment = StringAlignment.Center;
                    sfLetter.LineAlignment = StringAlignment.Near;
                    g.DrawString(letter, letterFont, letterBrush, new RectangleF(0, -1, 32, 13), sfLetter);
                }

                // Цифры снизу с чётким разделением от буквы
                string val = state.Percent.HasValue ? state.Percent.Value.ToString() : "--";
                float fontSize = val.Length >= 3 ? 13.5f : 16.5f;
                using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var textBrush = new SolidBrush(state.Percent.HasValue ? numColor : accent))
                using (var sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Far;
                    g.DrawString(val, font, textBrush, new RectangleF(0, 14, 32, 18), sf);
                }

                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        private void RenderWidget()
        {
            if (_widget.IsDisposed || _hideInOverflow) return;

            bool lightTheme = IsTaskbarLightTheme();
            bool showKb = _kbState.IsConnected;
            bool showMouse = _mouseState.IsConnected;
            bool showHeadset = _headsetState.IsConnected;
            if (!showKb && !showMouse && !showHeadset) { showKb = true; showMouse = true; }

            string renderKey = string.Format("{0}:{1}:{2}|{3}:{4}:{5}|{6}:{7}:{8}|{9}:{10}:{11}:{12}:{13}",
                showKb, _kbState.Percent, _kbState.IsCharging,
                showMouse, _mouseState.Percent, _mouseState.IsCharging,
                showHeadset, _headsetState.Percent, _headsetState.IsCharging,
                _isHovered, _isDetached, lightTheme, _widget.Width, _widget.Height);
            if (renderKey == _lastRenderKey) return;
            _lastRenderKey = renderKey;

            Color textNormal = lightTheme ? Color.FromArgb(245, 25, 28, 34) : Color.FromArgb(245, 240, 242, 246);

            using (var bmp = new Bitmap(_widget.Width, _widget.Height, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                Color bg;
                if (_isDetached)
                {
                    bg = _isHovered
                        ? (lightTheme ? Color.FromArgb(235, 240, 242, 248) : Color.FromArgb(235, 42, 45, 54))
                        : (lightTheme ? Color.FromArgb(215, 245, 247, 252) : Color.FromArgb(215, 28, 30, 36));
                }
                else
                {
                    bg = _isHovered
                        ? (lightTheme ? Color.FromArgb(28, 0, 0, 0) : Color.FromArgb(28, 255, 255, 255))
                        : Color.FromArgb(1, 255, 255, 255);
                }

                using (GraphicsPath bgPath = CreateRoundedRect(new Rectangle(0, 0, _widget.Width - 1, _widget.Height - 1), 5))
                using (var bgBrush = new SolidBrush(bg))
                {
                    g.FillPath(bgBrush, bgPath);
                    if (_isDetached || _isHovered)
                    {
                        Color border = _isDetached
                            ? (lightTheme ? Color.FromArgb(140, 180, 188, 200) : Color.FromArgb(140, 80, 86, 100))
                            : (lightTheme ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(35, 255, 255, 255));
                        using (var borderPen = new Pen(border, 1f))
                        {
                            g.DrawPath(borderPen, bgPath);
                        }
                    }
                }

                float s = _widget.Height / 26f;
                int curX = (int)Math.Round(6 * s);
                if (showKb)
                {
                    int secW = (int)Math.Round(60 * s);
                    DrawKeyboardSection(g, _kbState, curX, 0, secW, _widget.Height, textNormal, lightTheme, s);
                    curX += secW;
                }
                if (showMouse)
                {
                    int secW = (int)Math.Round(51 * s);
                    DrawMouseSection(g, _mouseState, curX, 0, secW, _widget.Height, textNormal, lightTheme, s);
                    curX += secW;
                }
                if (showHeadset)
                {
                    int secW = (int)Math.Round(53 * s);
                    DrawHeadphonesSection(g, _headsetState, curX, 0, secW, _widget.Height, textNormal, lightTheme, s);
                }

                _widget.SetBitmap(bmp);
            }
        }

        private static void DrawKeyboardSection(Graphics g, DeviceBatteryState state, int x, int y, int w, int h, Color textNormal, bool lightTheme, float s)
        {
            Color accent = GetLevelColor(state, lightTheme);
            int kw = Math.Max(12, (int)Math.Round(16 * s));
            int kh = Math.Max(7, (int)Math.Round(9 * s));
            int iconY = y + (h - kh) / 2;

            using (var pen = new Pen(accent, Math.Max(1f, 1.3f * s)))
            using (var brush = new SolidBrush(accent))
            {
                g.DrawRectangle(pen, x, iconY, kw, kh);
                int dotSize = Math.Max(1, (int)Math.Round(2 * s));
                int dotY = iconY + Math.Max(1, (int)Math.Round(2 * s));
                g.FillRectangle(brush, x + Math.Max(2, (int)Math.Round(2 * s)), dotY, dotSize, dotSize);
                g.FillRectangle(brush, x + (int)Math.Round(6 * s), dotY, dotSize, dotSize);
                g.FillRectangle(brush, x + (int)Math.Round(10 * s), dotY, dotSize, dotSize);
                g.FillRectangle(brush, x + (int)Math.Round(13 * s), dotY, Math.Max(1, dotSize - 1), dotSize);
                g.FillRectangle(brush, x + (int)Math.Round(4 * s), iconY + Math.Max(4, (int)Math.Round(6 * s)), Math.Max(4, kw / 2), Math.Max(1, (int)Math.Round(1 * s)));
            }

            int gap = Math.Max(3, (int)Math.Round(5 * s));
            DrawPercentText(g, state, x + kw + gap, y, w - kw - gap, h, accent, textNormal, s);
        }

        private static void DrawMouseSection(Graphics g, DeviceBatteryState state, int x, int y, int w, int h, Color textNormal, bool lightTheme, float s)
        {
            Color accent = GetLevelColor(state, lightTheme);
            int mw = Math.Max(8, (int)Math.Round(10 * s));
            int mh = Math.Max(10, (int)Math.Round(13 * s));
            int iconY = y + (h - mh) / 2;

            using (var pen = new Pen(accent, Math.Max(1f, 1.3f * s)))
            using (var brush = new SolidBrush(accent))
            {
                using (GraphicsPath gp = CreateRoundedRect(new Rectangle(x, iconY, mw, mh), Math.Max(3, (int)Math.Round(4 * s))))
                {
                    g.DrawPath(pen, gp);
                }
                g.FillRectangle(brush, x + mw / 2, iconY + Math.Max(2, (int)Math.Round(3 * s)), Math.Max(1, (int)Math.Round(1 * s)), Math.Max(2, (int)Math.Round(3 * s)));
            }

            int gap = Math.Max(3, (int)Math.Round(5 * s));
            DrawPercentText(g, state, x + mw + gap, y, w - mw - gap, h, accent, textNormal, s);
        }

        private static void DrawHeadphonesSection(Graphics g, DeviceBatteryState state, int x, int y, int w, int h, Color textNormal, bool lightTheme, float s)
        {
            Color accent = GetLevelColor(state, lightTheme);
            int hw = Math.Max(10, (int)Math.Round(12 * s));
            int hh = Math.Max(10, (int)Math.Round(12 * s));
            int iconY = y + (h - hh) / 2;

            using (var pen = new Pen(accent, Math.Max(1f, 1.3f * s)))
            using (var brush = new SolidBrush(accent))
            {
                g.DrawArc(pen, x + 1, iconY, hw - 2, hh - 2, 180, 180);
                int cupW = Math.Max(2, (int)Math.Round(3 * s));
                int cupH = Math.Max(4, (int)Math.Round(5 * s));
                int cupY = iconY + hh - cupH;
                g.FillRectangle(brush, x, cupY, cupW, cupH);
                g.FillRectangle(brush, x + hw - cupW, cupY, cupW, cupH);
            }

            int gap = Math.Max(3, (int)Math.Round(5 * s));
            DrawPercentText(g, state, x + hw + gap, y, w - hw - gap, h, accent, textNormal, s);
        }

        private static void DrawPercentText(Graphics g, DeviceBatteryState state, int x, int y, int w, int h, Color accent, Color textNormal, float s)
        {
            string label = state.Percent.HasValue ? (state.Percent.Value + "%") : "--";
            Color textColor = !state.Percent.HasValue ? accent : (state.IsCharging ? accent : textNormal);
            float baseFont = label.Length >= 4 ? 10.5f : 11.5f;

            using (var font = new Font("Segoe UI", baseFont * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(textColor))
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(label, font, brush, new RectangleF(x, y, w, h), sf);
            }

            if (state.IsCharging)
            {
                DrawChargingBolt(g, x - (int)Math.Round(5 * s), y + (int)Math.Round(4 * s), s, accent);
            }
        }

        private static void DrawChargingBolt(Graphics g, int x, int y, float s, Color color)
        {
            using (var brush = new SolidBrush(color))
            {
                PointF[] bolt = new PointF[]
                {
                    new PointF(x + 2.5f * s, y),
                    new PointF(x + 0.2f * s, y + 4.2f * s),
                    new PointF(x + 2.0f * s, y + 4.2f * s),
                    new PointF(x + 1.0f * s, y + 8.0f * s),
                    new PointF(x + 4.0f * s, y + 3.5f * s),
                    new PointF(x + 2.2f * s, y + 3.5f * s)
                };
                g.FillPolygon(brush, bolt);
            }
        }

        private static Color GetLevelColor(DeviceBatteryState state, bool lightTheme)
        {
            if (!state.Percent.HasValue) return lightTheme ? Color.FromArgb(120, 125, 135) : Color.FromArgb(150, 155, 165);
            if (state.IsCharging) return lightTheme ? Color.FromArgb(0, 135, 220) : Color.FromArgb(100, 210, 255);
            int p = state.Percent.Value;
            if (p <= 20) return lightTheme ? Color.FromArgb(220, 50, 50) : Color.FromArgb(255, 95, 95);
            if (p <= 45) return lightTheme ? Color.FromArgb(200, 135, 0) : Color.FromArgb(255, 205, 70);
            return lightTheme ? Color.FromArgb(25, 165, 75) : Color.FromArgb(110, 235, 130);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void LoadCachedLevels()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(StateKeyPath, false))
                {
                    if (key == null) return;
                    object kb = key.GetValue("KbPercent");
                    if (kb is int && (int)kb > 0 && (int)kb <= 100)
                        _kbState.Percent = (int)kb;

                    object ms = key.GetValue("MousePercent");
                    if (ms is int && (int)ms > 0 && (int)ms <= 100)
                        _mouseState.Percent = (int)ms;

                    object det = key.GetValue("IsDetached");
                    if (det is int)
                        _isDetached = ((int)det) == 1;

                    object ov = key.GetValue("HideInOverflow");
                    if (ov is int)
                        _hideInOverflow = ((int)ov) == 1;

                    object dx = key.GetValue("DetachedX");
                    if (dx is int)
                        _customX = (int)dx;

                    object dy = key.GetValue("DetachedY");
                    if (dy is int)
                        _customY = (int)dy;

                    object nl = key.GetValue("NotifyLow");
                    if (nl is int)
                        _notifyLow = ((int)nl) == 1;
                }
            }
            catch { }
        }

        private void SaveCachedLevels()
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(StateKeyPath))
                {
                    if (key == null) return;
                    if (_kbState.Percent.HasValue)
                        key.SetValue("KbPercent", _kbState.Percent.Value, RegistryValueKind.DWord);
                    if (_mouseState.Percent.HasValue)
                        key.SetValue("MousePercent", _mouseState.Percent.Value, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        private void SaveDetachState()
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(StateKeyPath))
                {
                    if (key == null) return;
                    key.SetValue("IsDetached", _isDetached ? 1 : 0, RegistryValueKind.DWord);
                    if (_customX.HasValue)
                        key.SetValue("DetachedX", _customX.Value, RegistryValueKind.DWord);
                    else
                        key.DeleteValue("DetachedX", false);
                    if (_customY.HasValue)
                        key.SetValue("DetachedY", _customY.Value, RegistryValueKind.DWord);
                    else
                        key.DeleteValue("DetachedY", false);
                }
            }
            catch { }
        }

        private static void SaveBoolSetting(string name, bool value)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(StateKeyPath))
                {
                    if (key != null)
                        key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        private static bool IsTaskbarLightTheme()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("SystemUsesLightTheme");
                        if (val is int) return ((int)val) == 1;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool IsStartupConfigured()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(StateKeyPath, false))
            {
                return key != null && key.GetValue("StartupConfigured") != null;
            }
        }

        private static void MarkStartupConfigured()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(StateKeyPath))
            {
                if (key != null) key.SetValue("StartupConfigured", 1, RegistryValueKind.DWord);
            }
        }

        private static bool IsStartupEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
            {
                return key != null && key.GetValue(AppName) != null;
            }
        }

        private static void SetStartupEnabled(bool enable)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                if (key == null) return;
                if (enable)
                    key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                else
                    key.DeleteValue(AppName, false);
            }
        }

        private void ShowDiagnostics()
        {
            string info = HidReader.GetDiagnosticsText();
            try { Clipboard.SetText(info); } catch { }
            MessageBox.Show(
                info + "\n\n(Список скопирован в буфер обмена)",
                "Диагностика устройств",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void SubmitDeviceToGitHub()
        {
            string info = HidReader.GetDiagnosticsText();
            string title = Uri.EscapeDataString("Новое устройство: добавление в devices.json");
            string body = Uri.EscapeDataString("Список HID-устройств с ПК:\n```\n" + info + "\n```\nМодель устройства / бренд:");
            string url = "https://github.com/klochser/BetteryTray/issues/new?title=" + title + "&body=" + body;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void UninstallApp()
        {
            DialogResult res = MessageBox.Show(
                "Удалить утилиту?",
                "Удаление утилиты",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (res != DialogResult.Yes) return;

            try
            {
                SetStartupEnabled(false);
                Registry.CurrentUser.DeleteSubKeyTree(StateKeyPath, false);
            }
            catch { }

            try
            {
                string installDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WirelessBatteryTray");
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    Arguments = string.Format("/c ping 127.0.0.1 -n 2 > nul & rmdir /s /q \"{0}\"", installDir),
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    CreateNoWindow = true
                };
                System.Diagnostics.Process.Start(psi);
            }
            catch { }

            ExitApp();
        }

        private void ExitApp()
        {
            _pollTimer.Stop();
            _restoreTimer.Stop();
            _pollTimer.Dispose();
            _restoreTimer.Dispose();
            _toolTip.Dispose();
            _menu.Dispose();
            if (_winEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_winEventHook);
                _winEventHook = IntPtr.Zero;
            }
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _kbTray.Visible = false;
            _mouseTray.Visible = false;
            _headsetTray.Visible = false;
            _kbTray.Dispose();
            _mouseTray.Dispose();
            _headsetTray.Dispose();
            if (_kbIconHandle != null) { IntPtr h = _kbIconHandle.Handle; _kbIconHandle.Dispose(); DestroyIcon(h); }
            if (_mouseIconHandle != null) { IntPtr h = _mouseIconHandle.Handle; _mouseIconHandle.Dispose(); DestroyIcon(h); }
            if (_headsetIconHandle != null) { IntPtr h = _headsetIconHandle.Handle; _headsetIconHandle.Dispose(); DestroyIcon(h); }
            _widget.Close();
            _widget.Dispose();
            Application.Exit();
        }

        private static void ApplyWin11MenuCorners(IntPtr handle)
        {
            try
            {
                int preference = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(handle, 33, ref preference, sizeof(int));
            }
            catch { }
        }

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }

    internal sealed class Win11MenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool _light;

        public Win11MenuRenderer() : base(new Win11ColorTable(IsLight()))
        {
            _light = IsLight();
            RoundedEdges = true;
        }

        private static bool IsLight()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int) return ((int)val) == 1;
                    }
                }
            }
            catch { }
            return false;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected && e.Item.Enabled)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color sel = _light ? Color.FromArgb(232, 236, 244) : Color.FromArgb(56, 60, 72);
                var rect = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                using (var gp = new GraphicsPath())
                using (var brush = new SolidBrush(sel))
                {
                    int d = 8;
                    gp.AddArc(rect.X, rect.Y, d, d, 180, 90);
                    gp.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
                    gp.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
                    gp.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
                    gp.CloseFigure();
                    e.Graphics.FillPath(brush, gp);
                }
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled)
                e.TextColor = _light ? Color.FromArgb(120, 125, 135) : Color.FromArgb(150, 155, 168);
            else
                e.TextColor = _light ? Color.FromArgb(24, 26, 32) : Color.FromArgb(242, 244, 248);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Color c = _light ? Color.FromArgb(220, 224, 232) : Color.FromArgb(58, 61, 70);
            int y = e.Item.Height / 2;
            using (var pen = new Pen(c))
            {
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color accent = _light ? Color.FromArgb(0, 103, 192) : Color.FromArgb(96, 205, 255);
            Rectangle r = e.ImageRectangle;
            using (var pen = new Pen(accent, 1.8f))
            {
                e.Graphics.DrawLines(pen, new Point[]
                {
                    new Point(r.Left + 3, r.Top + r.Height / 2),
                    new Point(r.Left + r.Width / 2 - 1, r.Bottom - 4),
                    new Point(r.Right - 3, r.Top + 4)
                });
            }
        }

        private sealed class Win11ColorTable : ProfessionalColorTable
        {
            private readonly bool _l;
            public Win11ColorTable(bool light) { _l = light; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground { get { return _l ? Color.FromArgb(248, 249, 252) : Color.FromArgb(36, 38, 44); } }
            public override Color MenuBorder { get { return _l ? Color.FromArgb(210, 214, 222) : Color.FromArgb(62, 65, 76); } }
            public override Color MenuItemBorder { get { return _l ? Color.FromArgb(225, 229, 236) : Color.FromArgb(56, 60, 70); } }
            public override Color MenuItemSelected { get { return _l ? Color.FromArgb(232, 236, 244) : Color.FromArgb(54, 57, 68); } }
            public override Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
            public override Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
            public override Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
        }
    }

    internal static class HidReader
    {
        private const uint DIGCF_PRESENT = 0x02;
        private const uint DIGCF_DEVICEINTERFACE = 0x10;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x01;
        private const uint FILE_SHARE_WRITE = 0x02;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid HidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetAttributes(SafeFileHandle HidDeviceObject, ref HIDD_ATTRIBUTES Attributes);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle HidDeviceObject, out IntPtr PreparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_FreePreparsedData(IntPtr PreparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetCaps(IntPtr PreparsedData, out HIDP_CAPS Capabilities);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetUsageValue(int ReportType, ushort UsagePage, ushort LinkCollection, ushort Usage, out uint UsageValue, IntPtr PreparsedData, byte[] Report, int ReportLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetInputReport(SafeFileHandle HidDeviceObject, byte[] ReportBuffer, int ReportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_SetFeature(SafeFileHandle HidDeviceObject, byte[] ReportBuffer, int ReportBufferLength);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool HidD_GetProductString(SafeFileHandle HidDeviceObject, System.Text.StringBuilder Buffer, int BufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetFeature(SafeFileHandle HidDeviceObject, byte[] ReportBuffer, int ReportBufferLength);

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public int cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(IntPtr ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr DeviceInfoSet, uint MemberIndex, ref SP_DEVINFO_DATA DeviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceProperty(IntPtr DeviceInfoSet, ref SP_DEVINFO_DATA DeviceInfoData, ref DEVPROPKEY PropertyKey, out uint PropertyType, byte[] PropertyBuffer, int PropertyBufferSize, out int RequiredSize, uint Flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, ref NativeOverlapped lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle hFile, byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, ref NativeOverlapped lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetOverlappedResult(SafeFileHandle hFile, ref NativeOverlapped lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

        private static string FindHidPath(ushort targetVid, ushort targetPid, ushort usagePage, ushort usage, bool overlapped, out SafeFileHandle handle)
        {
            handle = null;
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo == new IntPtr(-1)) return null;

            try
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, i, ref ifData); i++)
                {
                    uint needed;
                    SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                    if (needed == 0) continue;

                    IntPtr detailBuf = Marshal.AllocHGlobal((int)needed);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, detailBuf, needed, out needed, IntPtr.Zero))
                            continue;

                        string path = Marshal.PtrToStringAuto(IntPtr.Add(detailBuf, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        uint flags = overlapped ? FILE_FLAG_OVERLAPPED : 0;
                        SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);
                        if (h.IsInvalid)
                        {
                            h.Dispose();
                            continue;
                        }

                        var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                        IntPtr ppd;
                        var caps = new HIDP_CAPS();
                        if (HidD_GetAttributes(h, ref attr) &&
                            attr.VendorID == targetVid &&
                            (targetPid == 0 || attr.ProductID == targetPid) &&
                            HidD_GetPreparsedData(h, out ppd))
                        {
                            try
                            {
                                if (HidP_GetCaps(ppd, out caps) == 0x00110000 &&
                                    caps.UsagePage == usagePage &&
                                    (usage == 0 || caps.Usage == usage))
                                {
                                    handle = h;
                                    return path;
                                }
                            }
                            finally
                            {
                                HidD_FreePreparsedData(ppd);
                            }
                        }
                        h.Dispose();
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuf);
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devInfo);
            }
            return null;
        }

        private static void TryUpdateProductName(SafeFileHandle h, DeviceBatteryState state, string fallbackPrefix)
        {
            try
            {
                var sb = new System.Text.StringBuilder(256);
                if (HidD_GetProductString(h, sb, 256))
                {
                    string prod = sb.ToString().Trim();
                    if (!string.IsNullOrEmpty(prod) &&
                        !prod.Equals("2.4G Wireless Receiver", StringComparison.OrdinalIgnoreCase) &&
                        !prod.Equals("USB Receiver", StringComparison.OrdinalIgnoreCase) &&
                        !prod.Equals("HID Keyboard Device", StringComparison.OrdinalIgnoreCase) &&
                        !prod.Equals("HID-compliant mouse", StringComparison.OrdinalIgnoreCase))
                    {
                        state.Name = fallbackPrefix + " (" + prod + ")";
                        return;
                    }
                }
            }
            catch { }
            state.Name = fallbackPrefix;
        }

        private static readonly object _hidLock = new object();

        public static void InvalidateCaches()
        {
            lock (_hidLock)
            {
                _lastAutoScanUtc = DateTime.MinValue;
                _cachedKbPath = null;
                _cachedMousePath = null;
            }
        }

        private const string RemoteDbUrl = "https://raw.githubusercontent.com/klochser/BetteryTray/main/devices.json";
        private static readonly System.Collections.Generic.Dictionary<string, string> _remoteDb = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static DateTime _lastRemoteSyncUtc = DateTime.MinValue;

        public static void SyncRemoteDbAsync()
        {
            if ((DateTime.UtcNow - _lastRemoteSyncUtc).TotalMinutes < 5) return;
            _lastRemoteSyncUtc = DateTime.UtcNow;
            Task.Run(() =>
            {
                try
                {
                    System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; // TLS 1.2
                    var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(RemoteDbUrl);
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 5000;
                    req.UserAgent = "WirelessBatteryTray/1.0";
                    using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
                    using (var sr = new System.IO.StreamReader(resp.GetResponseStream(), System.Text.Encoding.UTF8))
                    {
                        string json = sr.ReadToEnd();
                        ParseAndCacheRemoteDb(json);
                        lock (_hidLock)
                        {
                            _lastAutoScanUtc = DateTime.MinValue;
                        }
                    }
                }
                catch { }
            });
        }

        private static void ParseAndCacheRemoteDb(string json)
        {
            if (string.IsNullOrEmpty(json)) return;
            var entries = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();
            var fieldRx = new System.Text.RegularExpressions.Regex(
                "\"(vid|pid|proto|role)\"\\s*:\\s*\"([^\"]+)\"",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            int i = 0;
            int len = json.Length;
            while (i < len)
            {
                int start = json.IndexOf('{', i);
                if (start < 0) break;
                int end = -1;
                bool inStr = false;
                bool esc = false;
                for (int j = start + 1; j < len; j++)
                {
                    char c = json[j];
                    if (esc) { esc = false; continue; }
                    if (c == '\\' && inStr) { esc = true; continue; }
                    if (c == '"') { inStr = !inStr; continue; }
                    if (!inStr)
                    {
                        if (c == '{') { start = j; }
                        else if (c == '}') { end = j; break; }
                    }
                }
                if (end < 0) break;
                i = end + 1;

                string block = json.Substring(start, end - start + 1);
                string vid = null, pid = null, proto = null, role = null;
                foreach (System.Text.RegularExpressions.Match fm in fieldRx.Matches(block))
                {
                    string k = fm.Groups[1].Value.ToLowerInvariant();
                    string v = fm.Groups[2].Value.Trim();
                    if (k == "vid") vid = v;
                    else if (k == "pid") pid = v;
                    else if (k == "proto") proto = v.ToLowerInvariant();
                    else if (k == "role") role = v.ToLowerInvariant();
                }

                if (vid != null && vid.Length == 4 && pid != null && pid.Length == 4 &&
                    !string.IsNullOrEmpty(proto) && (role == "kb" || role == "mouse" || role == "headset"))
                {
                    string vp = (vid + ":" + pid).ToUpperInvariant();
                    string val = proto + "|" + role;
                    entries.Add(new System.Collections.Generic.KeyValuePair<string, string>(vp, val));
                }
            }

            if (entries.Count == 0) return;

            lock (_remoteDb)
            {
                _remoteDb.Clear();
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\WirelessBatteryTray\DeviceDb"))
                {
                    foreach (var kv in entries)
                    {
                        _remoteDb[kv.Key] = kv.Value;
                        if (key != null) key.SetValue(kv.Key, kv.Value, RegistryValueKind.String);
                    }
                }
            }
        }

        private static bool TryGetDbMapping(ushort vid, ushort pid, out string proto, out string role)
        {
            proto = null;
            role = null;
            string vp = string.Format("{0:X4}:{1:X4}", vid, pid);
            string val = null;
            lock (_remoteDb)
            {
                _remoteDb.TryGetValue(vp, out val);
            }
            if (string.IsNullOrEmpty(val))
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(@"Software\WirelessBatteryTray\DeviceDb", false))
                    {
                        if (key != null) val = key.GetValue(vp) as string;
                    }
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(val))
            {
                var parts = val.Split('|');
                if (parts.Length == 2)
                {
                    proto = parts[0];
                    role = parts[1];
                    return true;
                }
            }
            return false;
        }

        private static DateTime _lastAutoScanUtc = DateTime.MinValue;
        private static readonly System.Collections.Generic.List<DiscoveredHid> _autoDevices = new System.Collections.Generic.List<DiscoveredHid>();

        private sealed class DiscoveredHid
        {
            public string Path;
            public ushort Vid;
            public ushort Pid;
            public string Proto; // "hid_bat", "compx20", "logi_hidpp"
            public string Role;  // "kb", "mouse", "headset"
            public string ProductName;
        }

        public static void PollAutoDiscovered(DeviceBatteryState kbState, DeviceBatteryState mouseState, DeviceBatteryState headsetState)
        {
            bool shouldScan;
            lock (_hidLock)
            {
                shouldScan = (DateTime.UtcNow - _lastAutoScanUtc).TotalSeconds >= 20;
                if (shouldScan) _lastAutoScanUtc = DateTime.UtcNow;
            }
            if (shouldScan)
            {
                ScanGenericProtocols();
            }

            DiscoveredHid[] snapshot;
            lock (_hidLock)
            {
                snapshot = _autoDevices.ToArray();
            }

            foreach (var dev in snapshot)
            {
                DeviceBatteryState target = dev.Role == "kb" ? kbState : (dev.Role == "headset" ? headsetState : mouseState);
                if (target.IsConnected && target.HasFreshReading && target.Source != dev.Proto) continue;

                int pct = 0;
                bool charging = false;
                if (dev.Proto == "hid_bat")
                {
                    pct = ReadStandardHidBattery(dev.Path);
                }
                else if (dev.Proto == "compx20")
                {
                    pct = ReadCompx20ByPath(dev.Path);
                }
                else if (dev.Proto == "compx17")
                {
                    pct = ReadCompx17ByPath(dev.Path, out charging);
                }
                else if (dev.Proto == "logi_hidpp")
                {
                    pct = ReadLogitechBattery(dev.Path, out charging);
                }
                else if (dev.Proto == "logi_headset")
                {
                    pct = ReadLogitechHeadsetBattery(dev.Path, out charging);
                }
                else if (dev.Proto == "mchose4d")
                {
                    pct = ReadMchose4DByPath(dev.Path, out charging);
                }
                else if (dev.Proto == "mchose")
                {
                    pct = ReadMchoseByPath(dev.Path, out charging);
                }
                else if (dev.Proto == "wired_dev")
                {
                    if (target.IsConnected && target.Source != "wired_dev") continue;
                    pct = target.Percent.HasValue ? target.Percent.Value : 100;
                    charging = true;
                }

                if (pct > 0 && pct <= 100)
                {
                    if (target.Percent.HasValue && dev.Proto != "logi_hidpp" && dev.Proto != "logi_headset" && dev.Proto != "compx17" && dev.Proto != "mchose4d" && dev.Proto != "mchose" && dev.Proto != "wired_dev")
                    {
                        if (pct > target.Percent.Value) target.InferredCharging = true;
                        else if (pct < target.Percent.Value) target.InferredCharging = false;
                        charging = target.InferredCharging;
                    }
                    target.IsConnected = true;
                    target.Percent = pct;
                    target.IsCharging = charging;
                    target.IsAsleep = false;
                    target.HasFreshReading = true;
                    target.MissCount = 0;
                    target.Source = dev.Proto;
                    if (!string.IsNullOrEmpty(dev.ProductName))
                    {
                        string prefix = dev.Role == "kb" ? "Клавиатура" : (dev.Role == "headset" ? "Наушники" : "Мышь");
                        target.Name = prefix + " (" + dev.ProductName + ")";
                    }
                    SaveDeviceToDb(dev.Vid, dev.Pid, dev.Proto, dev.Role);
                }
                else if (target.Source == dev.Proto)
                {
                    target.MissCount++;
                    if (target.MissCount >= 3 && !target.IsCharging)
                    {
                        target.IsConnected = false;
                        target.IsCharging = false;
                        target.InferredCharging = false;
                        target.Percent = null;
                    }
                }
            }
        }

        private static void ScanGenericProtocols()
        {
            var discovered = new System.Collections.Generic.List<DiscoveredHid>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo == new IntPtr(-1))
            {
                lock (_hidLock) { _autoDevices.Clear(); }
                return;
            }

            try
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, i, ref ifData); i++)
                {
                    uint needed;
                    SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                    if (needed == 0) continue;
                    IntPtr detailBuf = Marshal.AllocHGlobal((int)needed);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, detailBuf, needed, out needed, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringAuto(IntPtr.Add(detailBuf, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
                        {
                            if (h.IsInvalid) continue;
                            var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                            IntPtr ppd;
                            var caps = new HIDP_CAPS();
                            if (!HidD_GetAttributes(h, ref attr) || !HidD_GetPreparsedData(h, out ppd)) continue;
                            try
                            {
                                if (HidP_GetCaps(ppd, out caps) != 0x00110000) continue;

                                // Пропускаем уже обработанные основные VID/PID
                                if (attr.VendorID == 0x5253 || attr.VendorID == 0x3837) continue;
                                if (attr.VendorID == 0x3554 && attr.ProductID == 0xFA09) continue;

                                var psb = new System.Text.StringBuilder(128);
                                HidD_GetProductString(h, psb, 128);
                                string prod = psb.ToString().Trim();
                                string role = InferRoleFromName(prod);

                                string dbProto, dbRole;
                                if (TryGetDbMapping(attr.VendorID, attr.ProductID, out dbProto, out dbRole) &&
                                    (dbProto == "hid_bat" || dbProto == "compx20" || dbProto == "compx17" || dbProto == "logi_hidpp" || dbProto == "logi_headset" || dbProto == "mchose4d" || dbProto == "mchose"))
                                {
                                    if (caps.UsagePage >= 0xFF00 || caps.UsagePage == 0x0084 || caps.UsagePage == 0x0085)
                                    {
                                        discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = dbProto, Role = dbRole, ProductName = prod });
                                        continue;
                                    }
                                }

                                if (caps.UsagePage == 0x0084 || caps.UsagePage == 0x0085)
                                {
                                    discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = "hid_bat", Role = role, ProductName = prod });
                                }
                                else if (attr.VendorID == 0x046D && caps.UsagePage == 0xFF00 && caps.InputReportByteLength == 20 && caps.OutputReportByteLength == 20)
                                {
                                    discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = "logi_hidpp", Role = role, ProductName = prod });
                                }
                                else if (attr.VendorID == 0x046D && caps.UsagePage == 0xFF43 && caps.Usage == 0x0202)
                                {
                                    discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = "logi_headset", Role = "headset", ProductName = prod });
                                }
                                else if (caps.UsagePage >= 0xFF00 && caps.InputReportByteLength == 20 && caps.OutputReportByteLength == 20)
                                {
                                    discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = "compx20", Role = role == "mouse" && !prod.ToLowerInvariant().Contains("mouse") ? "kb" : role, ProductName = prod });
                                }
                                else if (caps.UsagePage >= 0xFF00 && caps.InputReportByteLength == 17 && caps.OutputReportByteLength == 17)
                                {
                                    discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = "compx17", Role = role, ProductName = prod });
                                }
                                else if (caps.UsagePage >= 0xFF00 && caps.InputReportByteLength == 64 && caps.OutputReportByteLength == 64)
                                {
                                    discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = "mchose4d", Role = role, ProductName = prod });
                                }
                                else if ((caps.UsagePage == 0x0001 && (caps.Usage == 0x0006 || caps.Usage == 0x0002)) &&
                                         prod.ToLowerInvariant().Contains("wired"))
                                {
                                    string wRole = caps.Usage == 0x0006 ? "kb" : "mouse";
                                    discovered.Add(new DiscoveredHid { Path = path, Vid = attr.VendorID, Pid = attr.ProductID, Proto = "wired_dev", Role = wRole, ProductName = prod });
                                }
                                else if (caps.UsagePage >= 0xFF00)
                                {
                                    // Неизвестное вендорное устройство: пробуем подтянуть свежую базу с GitHub (не чаще раза в 5 мин)
                                    SyncRemoteDbAsync();
                                }
                            }
                            finally { HidD_FreePreparsedData(ppd); }
                        }
                    }
                    finally { Marshal.FreeHGlobal(detailBuf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(devInfo); }
            lock (_hidLock)
            {
                _autoDevices.Clear();
                _autoDevices.AddRange(discovered);
            }
        }

        private static int ReadMchoseByPath(string path, out bool charging)
        {
            charging = false;
            try
            {
                using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 0;
                    byte[] req = new byte[65];
                    req[0] = 0x11;
                    req[1] = 0x06 ^ 0xFF;
                    for (int i = 2; i < 65; i++) req[i] = 0xFF;

                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (!HidD_SetFeature(h, req, 65))
                        {
                            Thread.Sleep(30);
                            continue;
                        }
                        Thread.Sleep(40);
                        byte[] res = new byte[65];
                        res[0] = 0x11;
                        if (!HidD_GetFeature(h, res, 65)) continue;
                        if (res[1] != (0x06 ^ 0xFF)) continue;
                        byte[] d = new byte[63];
                        bool anyNonZero = false;
                        for (int idx = 0; idx < 63; idx++)
                        {
                            d[idx] = (byte)(res[2 + idx] ^ 0xFF);
                            if (d[idx] != 0) anyNonZero = true;
                        }
                        if (!anyNonZero) continue;
                        byte pct = d[9];
                        byte charge = d[10];
                        if (pct > 0 && pct <= 100)
                        {
                            charging = charge == 1;
                            return pct;
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        private static string InferRoleFromName(string prod)
        {
            string l = (prod ?? "").ToLowerInvariant();
            if (l.Contains("key") || l.Contains("kb") || l.Contains("f75") || l.Contains("f87") || l.Contains("f99") || l.Contains("g75")) return "kb";
            if (l.Contains("head") || l.Contains("audio") || l.Contains("buds") || l.Contains("ear") ||
                l.Contains("arctis") || l.Contains("cloud") || l.Contains("g435") || l.Contains("g733") ||
                l.Contains("barracuda") || l.Contains("s9") || l.Contains("v9") || l.Contains("g9") || l.Contains("x9") ||
                l.Contains("гарнитур") || l.Contains("наушник")) return "headset";
            return "mouse";
        }

        private static int ReadStandardHidBattery(string path)
        {
            try
            {
                using (SafeFileHandle h = CreateFile(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 0;
                    IntPtr ppd;
                    var caps = new HIDP_CAPS();
                    if (!HidD_GetPreparsedData(h, out ppd)) return 0;
                    try
                    {
                        if (HidP_GetCaps(ppd, out caps) != 0x00110000) return 0;
                        int len = Math.Max(caps.InputReportByteLength, caps.FeatureReportByteLength);
                        if (len <= 0) return 0;
                        byte[] buf = new byte[len];
                        if (caps.FeatureReportByteLength > 0 && HidD_GetFeature(h, buf, caps.FeatureReportByteLength))
                        {
                            uint val;
                            if ((HidP_GetUsageValue(2, 0x0085, 0, 0x0066, out val, ppd, buf, caps.FeatureReportByteLength) == 0x00110000 ||
                                 HidP_GetUsageValue(2, 0x0085, 0, 0x0065, out val, ppd, buf, caps.FeatureReportByteLength) == 0x00110000) &&
                                val > 0 && val <= 100)
                                return (int)val;
                        }
                        if (caps.InputReportByteLength > 0 && HidD_GetInputReport(h, buf, caps.InputReportByteLength))
                        {
                            uint val;
                            if ((HidP_GetUsageValue(0, 0x0085, 0, 0x0066, out val, ppd, buf, caps.InputReportByteLength) == 0x00110000 ||
                                 HidP_GetUsageValue(0, 0x0085, 0, 0x0065, out val, ppd, buf, caps.InputReportByteLength) == 0x00110000) &&
                                val > 0 && val <= 100)
                                return (int)val;
                        }
                    }
                    finally { HidD_FreePreparsedData(ppd); }
                }
            }
            catch { }
            return 0;
        }

        private static int ReadMchose4DByPath(string path, out bool charging)
        {
            charging = false;
            try
            {
                using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 0;
                    using (var evW = new ManualResetEvent(false))
                    using (var evR = new ManualResetEvent(false))
                    {
                        byte[] wbuf = new byte[64];
                        wbuf[0] = 0x4D; wbuf[1] = 0x01; wbuf[2] = 0x01; wbuf[5] = 0x09; wbuf[8] = 0x08;
                        var ovW = new NativeOverlapped { EventHandle = evW.SafeWaitHandle.DangerousGetHandle() };
                        uint written;
                        if (!WriteFile(h, wbuf, 64, out written, ref ovW))
                        {
                            if (Marshal.GetLastWin32Error() != 997) return 0;
                            if (!evW.WaitOne(400)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovW, out d, true); return 0; }
                            GetOverlappedResult(h, ref ovW, out written, false);
                        }
                        for (int rAttempt = 0; rAttempt < 4; rAttempt++)
                        {
                            evR.Reset();
                            byte[] rbuf = new byte[64];
                            var ovR = new NativeOverlapped { EventHandle = evR.SafeWaitHandle.DangerousGetHandle() };
                            uint read;
                            if (!ReadFile(h, rbuf, 64, out read, ref ovR))
                            {
                                if (Marshal.GetLastWin32Error() != 997) return 0;
                                if (!evR.WaitOne(450)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovR, out d, true); return 0; }
                                GetOverlappedResult(h, ref ovR, out read, false);
                            }
                            if (read >= 21 && rbuf[0] == 0x4D && rbuf[4] == 0x00 && rbuf[5] == 0x09 && rbuf[18] != 0 && rbuf[20] > 0 && rbuf[20] <= 100)
                            {
                                charging = rbuf[19] == 1;
                                return rbuf[20];
                            }
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        private static int ReadCompx20ByPath(string path)
        {
            try
            {
                using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 0;
                    using (var evW = new ManualResetEvent(false))
                    using (var evR = new ManualResetEvent(false))
                    {
                        byte[] resp = SendAndRead20(h, evW, evR, new byte[] { 0x13, 0x4A, 0x01 });
                        if (resp != null && resp[0] == 0x13 && resp[1] == 0x4A && resp[5] > 0 && resp[5] <= 100)
                            return resp[5];
                    }
                }
            }
            catch { }
            return 0;
        }

        private static int ReadCompx17ByPath(string path, out bool charging)
        {
            charging = false;
            try
            {
                using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 0;
                    using (var evW = new ManualResetEvent(false))
                    using (var evR = new ManualResetEvent(false))
                    {
                        byte[] wbuf = new byte[17];
                        wbuf[0] = 0x08;
                        wbuf[1] = 0x04;
                        wbuf[16] = 0x49;

                        var ovW = new NativeOverlapped { EventHandle = evW.SafeWaitHandle.DangerousGetHandle() };
                        uint written;
                        if (!WriteFile(h, wbuf, 17, out written, ref ovW))
                        {
                            if (Marshal.GetLastWin32Error() != 997) return 0;
                            if (!evW.WaitOne(400)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovW, out d, true); return 0; }
                            GetOverlappedResult(h, ref ovW, out written, false);
                        }

                        for (int rAttempt = 0; rAttempt < 4; rAttempt++)
                        {
                            evR.Reset();
                            byte[] rbuf = new byte[17];
                            var ovR = new NativeOverlapped { EventHandle = evR.SafeWaitHandle.DangerousGetHandle() };
                            uint read;
                            if (!ReadFile(h, rbuf, 17, out read, ref ovR))
                            {
                                if (Marshal.GetLastWin32Error() != 997) return 0;
                                if (!evR.WaitOne(450)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovR, out d, true); return 0; }
                                GetOverlappedResult(h, ref ovR, out read, false);
                            }

                            if (read >= 8 && rbuf[0] == 0x08 && rbuf[1] == 0x04)
                            {
                                charging = rbuf[7] == 1;
                                if (rbuf[6] > 0 && rbuf[6] <= 100)
                                {
                                    return rbuf[6];
                                }
                                if (charging)
                                {
                                    return 100;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        private static int ReadLogitechHeadsetBattery(string path, out bool charging)
        {
            charging = false;
            try
            {
                using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 0;
                    using (var evW = new ManualResetEvent(false))
                    using (var evR = new ManualResetEvent(false))
                    {
                        byte[] wbuf = new byte[20];
                        wbuf[0] = 0x11;
                        wbuf[1] = 0xFF;
                        wbuf[2] = 0x06;
                        wbuf[3] = 0x0D;

                        var ovW = new NativeOverlapped { EventHandle = evW.SafeWaitHandle.DangerousGetHandle() };
                        uint written;
                        if (!WriteFile(h, wbuf, 20, out written, ref ovW))
                        {
                            if (Marshal.GetLastWin32Error() != 997) return 0;
                            if (!evW.WaitOne(400)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovW, out d, true); return 0; }
                            GetOverlappedResult(h, ref ovW, out written, false);
                        }

                        for (int rAttempt = 0; rAttempt < 3; rAttempt++)
                        {
                            evR.Reset();
                            byte[] rbuf = new byte[20];
                            var ovR = new NativeOverlapped { EventHandle = evR.SafeWaitHandle.DangerousGetHandle() };
                            uint read;
                            if (!ReadFile(h, rbuf, 20, out read, ref ovR))
                            {
                                if (Marshal.GetLastWin32Error() != 997) return 0;
                                if (!evR.WaitOne(450)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovR, out d, true); return 0; }
                                GetOverlappedResult(h, ref ovR, out read, false);
                            }

                            if (read >= 7 && rbuf[2] != 0xFF && rbuf[2] == 0x06)
                            {
                                charging = rbuf[6] == 0x03;
                                int mv = (rbuf[4] << 8) | rbuf[5];
                                if (mv >= 3300 && mv <= 4350)
                                {
                                    int pct = (int)Math.Round((mv - 3450.0) / (4180.0 - 3450.0) * 100.0);
                                    if (pct < 1) pct = 1;
                                    if (pct > 100) pct = 100;
                                    return pct;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        private static int ReadLogitechBattery(string path, out bool charging)
        {
            charging = false;
            try
            {
                using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                {
                    if (h.IsInvalid) return 0;
                    using (var evW = new ManualResetEvent(false))
                    using (var evR = new ManualResetEvent(false))
                    {
                        // HID++ 1.0 battery register 0x07 на индексе 0x01
                        byte[] resp = SendAndRead20(h, evW, evR, new byte[] { 0x10, 0x01, 0x81, 0x07, 0x00, 0x00, 0x00 });
                        if (resp != null && resp[0] == 0x10 && resp[2] == 0x81 && resp[3] == 0x07 && resp[4] > 0 && resp[4] <= 100)
                        {
                            charging = resp[6] == 0x03 || resp[6] == 0x01;
                            return resp[4];
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        private static void SaveDeviceToDb(ushort vid, ushort pid, string proto, string role)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\WirelessBatteryTray\DeviceDb"))
                {
                    if (key != null)
                        key.SetValue(string.Format("{0:X4}:{1:X4}", vid, pid), proto + "|" + role, RegistryValueKind.String);
                }
            }
            catch { }
        }

        public static string GetDiagnosticsText()
        {
            var sb = new System.Text.StringBuilder();
            var seen = new System.Collections.Generic.HashSet<string>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo != new IntPtr(-1))
            {
                try
                {
                    var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                    for (uint i = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, i, ref ifData); i++)
                    {
                        uint needed;
                        SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                        if (needed == 0) continue;
                        IntPtr detailBuf = Marshal.AllocHGlobal((int)needed);
                        try
                        {
                            Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                            if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, detailBuf, needed, out needed, IntPtr.Zero)) continue;
                            string path = Marshal.PtrToStringAuto(IntPtr.Add(detailBuf, 4));
                            if (string.IsNullOrEmpty(path)) continue;
                            using (SafeFileHandle h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
                            {
                                if (h.IsInvalid) continue;
                                var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                                IntPtr ppd;
                                var caps = new HIDP_CAPS();
                                if (HidD_GetAttributes(h, ref attr) && HidD_GetPreparsedData(h, out ppd))
                                {
                                    try
                                    {
                                        if (HidP_GetCaps(ppd, out caps) == 0x00110000 && caps.UsagePage >= 0xFF00)
                                        {
                                            var psb = new System.Text.StringBuilder(128);
                                            HidD_GetProductString(h, psb, 128);
                                            string line = string.Format("HID VID={0:X4} PID={1:X4} UP={2:X4} U={3:X4} ({4})",
                                                attr.VendorID, attr.ProductID, caps.UsagePage, caps.Usage, psb.ToString().Trim());
                                            if (seen.Add(line)) sb.AppendLine(line);
                                        }
                                    }
                                    finally { HidD_FreePreparsedData(ppd); }
                                }
                            }
                        }
                        finally { Marshal.FreeHGlobal(detailBuf); }
                    }
                }
                finally { SetupDiDestroyDeviceInfoList(devInfo); }
            }
            if (sb.Length == 0) sb.AppendLine("Вендорных HID-интерфейсов не найдено.");
            return sb.ToString().Trim();
        }

        private static string _cachedKbPath;
        private static string _cachedMousePath;

        private static SafeFileHandle OpenCachedOrFind(ref string cachedPath, ushort vid, ushort pid, ushort usagePage, ushort usage, bool overlapped)
        {
            uint flags = overlapped ? FILE_FLAG_OVERLAPPED : 0;
            string currentPath;
            lock (_hidLock) { currentPath = cachedPath; }
            if (!string.IsNullOrEmpty(currentPath))
            {
                SafeFileHandle h = CreateFile(currentPath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);
                if (!h.IsInvalid) return h;
                h.Dispose();
                lock (_hidLock) { cachedPath = null; }
            }
            SafeFileHandle found;
            string newPath = FindHidPath(vid, pid, usagePage, usage, overlapped, out found);
            lock (_hidLock) { cachedPath = newPath; }
            return found;
        }

        public static void PollCompxKeyboard(DeviceBatteryState state)
        {
            SafeFileHandle h = OpenCachedOrFind(ref _cachedKbPath, 0x3554, 0xFA09, 0xFF02, 0x0000, true);
            if (h == null || h.IsInvalid)
            {
                // Режим провода: если ресивера 0xFA09 нет, проверяем проводную клавиатуру VID_3554 (исключая мыши и донглы)
                SafeFileHandle wired;
                string wiredPath = FindHidPath(0x3554, 0x0000, 0x0001, 0x0006, false, out wired);
                if (wired != null && !wired.IsInvalid)
                {
                    var psb = new System.Text.StringBuilder(128);
                    HidD_GetProductString(wired, psb, 128);
                    string pLower = psb.ToString().Trim().ToLowerInvariant();
                    bool isMouseOrDongle = pLower.Contains("mouse") || pLower.Contains("dongle") || pLower.Contains("receiver");
                    if (!isMouseOrDongle)
                    {
                        TryUpdateProductName(wired, state, "Клавиатура");
                        wired.Dispose();
                        state.IsConnected = true;
                        state.IsCharging = true;
                        state.IsAsleep = false;
                        state.Source = "compx_kb";
                        if (!state.Percent.HasValue) state.Percent = 100;
                        state.HasFreshReading = true;
                        state.MissCount = 0;
                        return;
                    }
                    wired.Dispose();
                }

                if (string.IsNullOrEmpty(state.Source) || state.Source == "compx_kb")
                {
                    state.IsConnected = false;
                    state.IsCharging = false;
                    state.InferredCharging = false;
                    state.Percent = null;
                    state.MissCount = 0;
                }
                return;
            }

            state.Source = "compx_kb";

            TryUpdateProductName(h, state, "Клавиатура");
            using (h)
            using (var evW = new ManualResetEvent(false))
            using (var evR = new ManualResetEvent(false))
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    byte[] resp = SendAndRead20(h, evW, evR, new byte[] { 0x13, 0x4A, 0x01 });
                    if (resp != null && resp[0] == 0x13 && resp[1] == 0x4A)
                    {
                        byte pct = resp[5];
                        if (pct > 0 && pct <= 100)
                        {
                            if (state.Percent.HasValue)
                            {
                                if (pct > state.Percent.Value) state.InferredCharging = true;
                                else if (pct < state.Percent.Value) state.InferredCharging = false;
                            }
                            state.Percent = pct;
                            state.IsCharging = state.InferredCharging;
                            state.IsAsleep = false;
                            state.IsConnected = true;
                            state.HasFreshReading = true;
                            state.MissCount = 0;
                            return;
                        }
                    }
                    Thread.Sleep(50);
                }
                state.MissCount++;
                if (state.MissCount >= 3)
                {
                    state.IsConnected = false;
                    state.IsCharging = false;
                    state.InferredCharging = false;
                    state.Percent = null;
                }
                else
                {
                    state.IsAsleep = true;
                }
            }
        }

        private static byte[] SendAndRead20(SafeFileHandle h, ManualResetEvent evW, ManualResetEvent evR, byte[] cmd)
        {
            evW.Reset();
            evR.Reset();

            byte[] wbuf = new byte[20];
            Array.Copy(cmd, wbuf, Math.Min(cmd.Length, 20));

            var ovW = new NativeOverlapped { EventHandle = evW.SafeWaitHandle.DangerousGetHandle() };
            uint written;
            if (!WriteFile(h, wbuf, 20, out written, ref ovW))
            {
                if (Marshal.GetLastWin32Error() != 997) return null;
                if (!evW.WaitOne(400)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovW, out d, true); return null; }
                GetOverlappedResult(h, ref ovW, out written, false);
            }

            for (int rAttempt = 0; rAttempt < 4; rAttempt++)
            {
                evR.Reset();
                byte[] rbuf = new byte[20];
                var ovR = new NativeOverlapped { EventHandle = evR.SafeWaitHandle.DangerousGetHandle() };
                uint read;
                if (!ReadFile(h, rbuf, 20, out read, ref ovR))
                {
                    if (Marshal.GetLastWin32Error() != 997) return null;
                    if (!evR.WaitOne(450)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovR, out d, true); return null; }
                    GetOverlappedResult(h, ref ovR, out read, false);
                }

                if (read >= 7)
                {
                    if (cmd.Length >= 2 && rbuf[0] == cmd[0] && rbuf[1] == cmd[1])
                        return rbuf;
                    if (cmd.Length < 2)
                        return rbuf;
                }
            }
            return null;
        }

        public static void PollBluetoothDevices(DeviceBatteryState kbState, DeviceBatteryState mouseState, DeviceBatteryState headsetState)
        {
            const uint DIGCF_ALLCLASSES = 0x04;
            IntPtr devInfo = SetupDiGetClassDevs(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
            if (devInfo == new IntPtr(-1)) return;

            var keyBattery = new DEVPROPKEY { fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), pid = 2 };
            var keyName = new DEVPROPKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
            var keyClass = new DEVPROPKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 8 };

            try
            {
                var devData = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                for (uint i = 0; SetupDiEnumDeviceInfo(devInfo, i, ref devData); i++)
                {
                    byte[] batBuf = new byte[4];
                    uint propType;
                    int reqSize;
                    if (!SetupDiGetDeviceProperty(devInfo, ref devData, ref keyBattery, out propType, batBuf, batBuf.Length, out reqSize, 0))
                        continue;

                    int pct = batBuf[0];
                    if (pct <= 0 || pct > 100) continue;

                    string name = ReadDevPropString(devInfo, ref devData, ref keyName);
                    string cls = ReadDevPropString(devInfo, ref devData, ref keyClass);
                    string lower = (name + " " + cls).ToLowerInvariant();

                    if ((cls.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) || lower.Contains("keyboard") || lower.Contains("клавиатур")) && !kbState.IsConnected)
                    {
                        if (kbState.Percent.HasValue)
                        {
                            if (pct > kbState.Percent.Value) kbState.InferredCharging = true;
                            else if (pct < kbState.Percent.Value) kbState.InferredCharging = false;
                        }
                        kbState.IsConnected = true;
                        kbState.Percent = pct;
                        kbState.IsCharging = kbState.InferredCharging;
                        kbState.IsAsleep = false;
                        kbState.Source = "bt";
                        if (!string.IsNullOrEmpty(name)) kbState.Name = "Клавиатура (" + name + ")";
                    }
                    else if ((cls.Equals("Mouse", StringComparison.OrdinalIgnoreCase) || lower.Contains("mouse") || lower.Contains("мыш")) && !mouseState.IsConnected)
                    {
                        if (mouseState.Percent.HasValue)
                        {
                            if (pct > mouseState.Percent.Value) mouseState.InferredCharging = true;
                            else if (pct < mouseState.Percent.Value) mouseState.InferredCharging = false;
                        }
                        mouseState.IsConnected = true;
                        mouseState.Percent = pct;
                        mouseState.IsCharging = mouseState.InferredCharging;
                        mouseState.IsAsleep = false;
                        mouseState.Source = "bt";
                        if (!string.IsNullOrEmpty(name)) mouseState.Name = "Мышь (" + name + ")";
                    }
                    else if ((lower.Contains("head") || lower.Contains("airpods") || lower.Contains("buds") ||
                             lower.Contains("audio") || lower.Contains("hands-free") || lower.Contains("наушник") || lower.Contains("гарнитур")) && !headsetState.IsConnected)
                    {
                        if (headsetState.Percent.HasValue)
                        {
                            if (pct > headsetState.Percent.Value) headsetState.InferredCharging = true;
                            else if (pct < headsetState.Percent.Value) headsetState.InferredCharging = false;
                        }
                        headsetState.IsConnected = true;
                        headsetState.Percent = pct;
                        headsetState.IsAsleep = false;
                        headsetState.IsCharging = headsetState.InferredCharging;
                        headsetState.Source = "bt";
                        if (!string.IsNullOrEmpty(name)) headsetState.Name = "Наушники (" + name + ")";
                    }
                }

                // Проводной fallback для USB-гарнитуры, если беспроводных наушников с батареей не найдено
                if (!headsetState.IsConnected)
                {
                    for (uint i = 0; SetupDiEnumDeviceInfo(devInfo, i, ref devData); i++)
                    {
                        string cls = ReadDevPropString(devInfo, ref devData, ref keyClass);
                        if (!cls.Equals("AudioEndpoint", StringComparison.OrdinalIgnoreCase) &&
                            !cls.Equals("MEDIA", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string name = ReadDevPropString(devInfo, ref devData, ref keyName);
                        string lower = name.ToLowerInvariant();
                        if (lower.Contains("usb") &&
                            (lower.Contains("headset") || lower.Contains("headphone") || lower.Contains("гарнитур") || lower.Contains("наушник")))
                        {
                            headsetState.IsConnected = true;
                            headsetState.IsCharging = true;
                            headsetState.IsAsleep = false;
                            if (!headsetState.Percent.HasValue) headsetState.Percent = 100;
                            headsetState.Name = "Наушники (" + name + ")";
                            break;
                        }
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devInfo);
            }
        }

        private static string ReadDevPropString(IntPtr devInfo, ref SP_DEVINFO_DATA devData, ref DEVPROPKEY key)
        {
            byte[] buf = new byte[512];
            uint propType;
            int reqSize;
            if (!SetupDiGetDeviceProperty(devInfo, ref devData, ref key, out propType, buf, buf.Length, out reqSize, 0))
                return "";
            int len = Math.Min(reqSize, buf.Length);
            return System.Text.Encoding.Unicode.GetString(buf, 0, len).TrimEnd('\0').Trim();
        }

        public static void PollMchoseMouse(DeviceBatteryState state)
        {
            SafeFileHandle h = OpenCachedOrFind(ref _cachedMousePath, 0x5253, 0x0000, 0xFF01, 0x0001, false);
            if (h == null || h.IsInvalid)
            {
                h = OpenCachedOrFind(ref _cachedMousePath, 0x3837, 0x0000, 0xFF01, 0x0001, false);
            }
            if (h == null || h.IsInvalid)
            {
                // Режим провода: если ресивера 0xFF01 нет, проверяем проводную мышь VID_5253 / VID_3837 / VID_3554
                SafeFileHandle wired;
                string wp = FindHidPath(0x5253, 0x0000, 0x0001, 0x0002, false, out wired);
                if (wired == null || wired.IsInvalid)
                    wp = FindHidPath(0x3837, 0x0000, 0x0001, 0x0002, false, out wired);
                if (wired == null || wired.IsInvalid)
                {
                    wp = FindHidPath(0x3554, 0x0000, 0x0001, 0x0002, false, out wired);
                    if (wired != null && !wired.IsInvalid)
                    {
                        var psb = new System.Text.StringBuilder(128);
                        HidD_GetProductString(wired, psb, 128);
                        string pl = psb.ToString().Trim().ToLowerInvariant();
                        if (pl.Contains("dongle") || pl.Contains("receiver"))
                        {
                            wired.Dispose();
                            wired = null;
                        }
                    }
                }

                if (wired != null && !wired.IsInvalid)
                {
                    TryUpdateProductName(wired, state, "Мышь");
                    wired.Dispose();
                    state.IsConnected = true;
                    state.IsCharging = true;
                    state.IsAsleep = false;
                    if (!state.Percent.HasValue) state.Percent = 100;
                    state.HasFreshReading = true;
                    state.MissCount = 0;
                    return;
                }

                if (string.IsNullOrEmpty(state.Source) || state.Source == "mchose")
                {
                    state.IsConnected = false;
                    state.IsCharging = false;
                    state.Percent = null;
                    state.MissCount = 0;
                }
                return;
            }

            state.Source = "mchose";

            TryUpdateProductName(h, state, "Мышь");
            using (h)
            {
                byte[] req = new byte[65];
                req[0] = 0x11;
                req[1] = 0x06 ^ 0xFF;
                for (int i = 2; i < 65; i++) req[i] = 0xFF;

                for (int attempt = 0; attempt < 4; attempt++)
                {
                    if (!HidD_SetFeature(h, req, 65))
                    {
                        Thread.Sleep(30);
                        continue;
                    }
                    Thread.Sleep(40);

                    byte[] res = new byte[65];
                    res[0] = 0x11;
                    if (!HidD_GetFeature(h, res, 65)) continue;
                    if (res[1] != (0x06 ^ 0xFF)) continue;

                    byte[] d = new byte[63];
                    bool anyNonZero = false;
                    for (int i = 0; i < 63; i++)
                    {
                        d[i] = (byte)(res[2 + i] ^ 0xFF);
                        if (d[i] != 0) anyNonZero = true;
                    }
                    if (!anyNonZero) continue;

                    byte pct = d[9];
                    byte charge = d[10];

                    if (pct > 0 && pct <= 100)
                    {
                        state.Percent = pct;
                        state.IsCharging = charge == 1;
                        state.IsAsleep = false;
                        state.IsConnected = true;
                        state.HasFreshReading = true;
                        state.MissCount = 0;
                    }
                    else
                    {
                        state.IsCharging = charge == 1;
                        state.MissCount++;
                        if (state.MissCount >= 3 && !state.IsCharging)
                        {
                            state.IsConnected = false;
                            state.Percent = null;
                        }
                        else
                        {
                            state.IsAsleep = true;
                        }
                    }
                    return;
                }

                if (PollMchose4D(state)) return;

                state.MissCount++;
                if (state.MissCount >= 3)
                {
                    state.IsConnected = false;
                    state.IsCharging = false;
                    state.InferredCharging = false;
                    state.Percent = null;
                }
            }
        }

        private static bool PollMchose4D(DeviceBatteryState state)
        {
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr devInfo = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo == new IntPtr(-1)) return false;

            try
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, i, ref ifData); i++)
                {
                    uint needed;
                    SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                    if (needed == 0) continue;
                    IntPtr detailBuf = Marshal.AllocHGlobal((int)needed);
                    try
                    {
                        Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(devInfo, ref ifData, detailBuf, needed, out needed, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringAuto(IntPtr.Add(detailBuf, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        using (SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero))
                        {
                            if (h.IsInvalid) continue;
                            var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                            IntPtr ppd;
                            var caps = new HIDP_CAPS();
                            if (!HidD_GetAttributes(h, ref attr) || (attr.VendorID != 0x3837 && attr.VendorID != 0x5253)) continue;
                            if (!HidD_GetPreparsedData(h, out ppd)) continue;
                            try
                            {
                                if (HidP_GetCaps(ppd, out caps) != 0x00110000 || caps.UsagePage != 0xFF01 || caps.Usage != 0x0001) continue;
                            }
                            finally { HidD_FreePreparsedData(ppd); }

                            int outLen = caps.OutputReportByteLength > 0 ? (int)caps.OutputReportByteLength : 64;
                            int inLen = caps.InputReportByteLength > 0 ? (int)caps.InputReportByteLength : 64;
                            if (outLen < 9 || inLen < 21) continue;

                            using (var evW = new ManualResetEvent(false))
                            using (var evR = new ManualResetEvent(false))
                            {
                                byte[] wbuf = new byte[outLen];
                                wbuf[0] = 0x4D; wbuf[1] = 0x01; wbuf[2] = 0x01; wbuf[5] = 0x09; wbuf[8] = 0x08;
                                var ovW = new NativeOverlapped { EventHandle = evW.SafeWaitHandle.DangerousGetHandle() };
                                uint written;
                                if (!WriteFile(h, wbuf, (uint)outLen, out written, ref ovW))
                                {
                                    if (Marshal.GetLastWin32Error() != 997) continue;
                                    if (!evW.WaitOne(400)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovW, out d, true); continue; }
                                    GetOverlappedResult(h, ref ovW, out written, false);
                                }

                                for (int rAttempt = 0; rAttempt < 5; rAttempt++)
                                {
                                    evR.Reset();
                                    byte[] rbuf = new byte[inLen];
                                    var ovR = new NativeOverlapped { EventHandle = evR.SafeWaitHandle.DangerousGetHandle() };
                                    uint read;
                                    if (!ReadFile(h, rbuf, (uint)inLen, out read, ref ovR))
                                    {
                                        if (Marshal.GetLastWin32Error() != 997) break;
                                        if (!evR.WaitOne(450)) { CancelIoEx(h, IntPtr.Zero); uint d; GetOverlappedResult(h, ref ovR, out d, true); break; }
                                        GetOverlappedResult(h, ref ovR, out read, false);
                                    }

                                    if (read >= 21 && rbuf[0] == 0x4D && rbuf[1] == 0x01 && rbuf[4] == 0x00 && rbuf[5] == 0x09)
                                    {
                                        byte conn = rbuf[18];
                                        byte charge = rbuf[19];
                                        byte pct = rbuf[20];
                                        if (conn != 0 && pct > 0 && pct <= 100)
                                        {
                                            TryUpdateProductName(h, state, "Мышь");
                                            state.Percent = pct;
                                            state.IsCharging = charge == 1;
                                            state.IsAsleep = false;
                                            state.IsConnected = true;
                                            state.HasFreshReading = true;
                                            state.MissCount = 0;
                                            state.Source = "mchose";
                                            return true;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    finally { Marshal.FreeHGlobal(detailBuf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(devInfo); }
            return false;
        }
    }
}
