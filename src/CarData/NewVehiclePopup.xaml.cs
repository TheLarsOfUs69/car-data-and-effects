using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Popup for a newly detected, still unknown sim car:
    /// title, vehicle name, engine selection, class selection, hint,
    /// detected max/idle RPM, OK/Cancel.
    /// A separate topmost window that also stays above the game.
    /// Can only be closed via OK, Cancel or ESC (Alt+F4 is ignored).
    /// </summary>
    public partial class NewVehiclePopup : Window
    {
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly Brush PlausibleBrush = CreateFrozenBrush(Color.FromRgb(0x2E, 0xA0, 0x43));
        private static readonly Brush ImplausibleBrush = CreateFrozenBrush(Color.FromRgb(0xE5, 0x53, 0x4B));

        private static Brush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        /// <summary>Keeps the popup readable if SimHub does not provide the brush of its theme.</summary>
        private void UseDefaultBrush(string key, Color color)
        {
            if (TryFindResource(key) == null) { Resources[key] = CreateFrozenBrush(color); }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

        private string _carName;
        private double _lastMaxRpm;
        private double _lastRpms;
        private bool _lastEngineStarted;
        private bool _allowClose;
        private bool _finished;
        private Application _app;

        /// <summary>Key of the sim car this popup was opened for (CarId or CarModel).</summary>
        public string CarKey { get; private set; }

        /// <summary>Raised when OK was clicked or Enter was pressed. The receiver closes the popup.</summary>
        public event EventHandler Accepted;

        /// <summary>Raised when Cancel or ESC was chosen. The receiver closes the popup.</summary>
        public event EventHandler Cancelled;

        public NewVehiclePopup(string carKey, string carName, IEnumerable<Choice> engines, IEnumerable<Choice> classes)
        {
            InitializeComponent();
            UseDefaultBrush("BlackBrush", Colors.White);
            UseDefaultBrush("WhiteBrush", Color.FromRgb(0x25, 0x25, 0x25));
            UseDefaultBrush("AccentColorBrush", Color.FromRgb(0x11, 0x9E, 0xDA));

            CarKey = carKey ?? "";
            _carName = (carName ?? "").Trim();
            EngineCombo.ItemsSource = engines ?? Enumerable.Empty<Choice>();
            ClassCombo.ItemsSource = classes ?? Enumerable.Empty<Choice>();
            EngineCombo.SelectedIndex = EngineCombo.Items.Count > 0 ? 0 : -1;
            ClassCombo.SelectedIndex = ClassCombo.Items.Count > 0 ? 0 : -1;

            UpdateCarName(_carName);
            UpdateLiveValues(0, 0, false);
            Loc.LanguageChanged += Loc_LanguageChanged;

            Loaded += delegate
            {
                OkButton.Focus();
                Activate();
                AttachAppEvents();
            };
            Closed += delegate
            {
                Loc.LanguageChanged -= Loc_LanguageChanged;
                DetachAppEvents();
            };
        }

        private void Loc_LanguageChanged(object sender, EventArgs e)
        {
            // The language binding updates the bound texts (hint, buttons) by itself;
            // the dynamic lines are rebuilt here.
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(RefreshLocalizedLines)); } catch { }
                return;
            }
            RefreshLocalizedLines();
        }

        private void RefreshLocalizedLines()
        {
            if (_finished) { return; }
            UpdateCarName(_carName);
            UpdateLiveValues(_lastMaxRpm, _lastRpms, _lastEngineStarted);
        }

        private void AttachAppEvents()
        {
            if (_app != null) { return; }
            _app = Application.Current;
            if (_app == null) { return; }
            // The popup must not block when SimHub or Windows shuts down.
            _app.Exit += App_Exit;
            _app.SessionEnding += App_SessionEnding;
        }

        private void DetachAppEvents()
        {
            if (_app == null) { return; }
            _app.Exit -= App_Exit;
            _app.SessionEnding -= App_SessionEnding;
            _app = null;
        }

        private void App_Exit(object sender, ExitEventArgs e) { _allowClose = true; }

        private void App_SessionEnding(object sender, SessionEndingCancelEventArgs e) { _allowClose = true; }

        public string SelectedEngineId
        {
            get
            {
                var choice = EngineCombo.SelectedItem as Choice;
                return choice != null ? (choice.Id ?? "") : "";
            }
        }

        public string SelectedClassId
        {
            get
            {
                var choice = ClassCombo.SelectedItem as Choice;
                return choice != null ? (choice.Id ?? "") : "";
            }
        }

        /// <summary>Updates the car name in case the game provides the model name later.</summary>
        public void UpdateCarName(string carName)
        {
            var name = (carName ?? "").Trim();
            if (name.Length > 0) { _carName = name; } else { name = _carName; }
            if (name.Length == 0) { name = Loc.T("Popup_UnknownCar"); }
            CarText.Text = name;
        }

        /// <summary>
        /// Updates the detected live values: max RPM (DataCorePlugin.GameData.MaxRpm) and
        /// idle RPM (DataCorePlugin.GameData.Rpms). Plausible values have a green dot,
        /// 0 or implausible values a red one. An idle RPM of 0 is green while the engine is started (electric car).
        /// </summary>
        public void UpdateLiveValues(double liveMaxRpm, double liveRpms, bool engineStarted)
        {
            _lastMaxRpm = liveMaxRpm;
            _lastRpms = liveRpms;
            _lastEngineStarted = engineStarted;
            MaxRpmText.Text = FormatRpm(liveMaxRpm);
            MaxRpmDot.Fill = EngineModel.IsPlausibleLiveMaxRpm(liveMaxRpm) ? PlausibleBrush : ImplausibleBrush;
            IdleRpmText.Text = FormatRpm(liveRpms);
            IdleRpmDot.Fill = EngineModel.IsPlausibleLiveIdleRpm(liveRpms, liveMaxRpm, engineStarted) ? PlausibleBrush : ImplausibleBrush;
        }

        private static string FormatRpm(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) { return "0"; }
            return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Dragging text/background/border with the left mouse button moves the borderless window.</summary>
        private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) { return; }
            // Do not treat clicks on controls (buttons, drop-down lists) as dragging.
            var dep = e.OriginalSource as DependencyObject;
            while (dep != null && !ReferenceEquals(dep, sender))
            {
                if (dep is ButtonBase || dep is ComboBox || dep is ComboBoxItem || dep is ScrollBar) { return; }
                var visual = dep as Visual;
                dep = visual != null ? VisualTreeHelper.GetParent(visual) : LogicalTreeHelper.GetParent(dep);
            }
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        /// <summary>Closes the popup from the plugin (e.g. car changed, already known, game closed).</summary>
        public void CloseFromPlugin()
        {
            if (!Dispatcher.CheckAccess())
            {
                try { Dispatcher.BeginInvoke(new Action(CloseFromPlugin)); } catch { }
                return;
            }
            _finished = true;
            _allowClose = true;
            try { Close(); } catch (InvalidOperationException) { }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            MakeTopmost();
        }

        private void MakeTopmost()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                }
            }
            catch
            {
                // Topmost is already set via the window property.
            }
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            Accept();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Cancel();
        }

        private void Accept()
        {
            if (_finished) { return; }
            _finished = true;
            var handler = Accepted;
            if (handler != null) { handler(this, EventArgs.Empty); }
            else { CloseFromPlugin(); }
        }

        private void Cancel()
        {
            if (_finished) { return; }
            _finished = true;
            var handler = Cancelled;
            if (handler != null) { handler(this, EventArgs.Empty); }
            else { CloseFromPlugin(); }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (EngineCombo.IsDropDownOpen) { EngineCombo.IsDropDownOpen = false; e.Handled = true; return; }
                if (ClassCombo.IsDropDownOpen) { ClassCombo.IsDropDownOpen = false; e.Handled = true; return; }
                e.Handled = true;
                Cancel();
            }
            else if (e.Key == Key.Enter)
            {
                // While a drop-down list is open, the item itself handles the Enter key.
                if (EngineCombo.IsDropDownOpen || ClassCombo.IsDropDownOpen) { return; }
                var focused = Keyboard.FocusedElement;
                // On "Cancel" (or any other button), Enter should trigger that button.
                if (focused is ButtonBase && !ReferenceEquals(focused, OkButton)) { return; }
                if (focused is ComboBox || focused is ComboBoxItem) { return; }
                e.Handled = true;
                Accept();
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!_allowClose)
            {
                // Ignore Alt+F4 (and any other attempt to close from outside); only OK, Cancel, ESC
                // and closing by the plugin are allowed.
                e.Cancel = true;
                return;
            }
            _finished = true;
        }
    }
}
