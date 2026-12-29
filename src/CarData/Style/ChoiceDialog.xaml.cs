using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace User.CarDataPlugin
{
    /// <summary>One check box of a <see cref="ChoiceDialog"/>.</summary>
    public sealed class ChoiceItem
    {
        public string Text { get; set; }
        public bool IsChecked { get; set; }
        /// <summary>Anything of the plugin that belongs to this choice.</summary>
        public object Tag { get; set; }
    }

    /// <summary>Texts of the popup in the language of the plugin.</summary>
    public sealed class ChoiceTexts
    {
        public string Title { get; set; }
        public string Message { get; set; }
        public string Backup { get; set; } = "Back up the current settings first";
        public string Ok { get; set; } = "OK";
        public string Cancel { get; set; } = "Cancel";
    }

    /// <summary>
    /// Popup with check boxes, e.g. for the sections of an export or import. If the choice would replace something, it shows a warning and offers a backup.
    /// The second constructor shows only a message with OK, e.g. the result.
    /// </summary>
    public partial class ChoiceDialog : Window
    {
        private readonly List<ChoiceItem> _items = new List<ChoiceItem>();
        private readonly Func<IList<ChoiceItem>, string> _warning;
        private readonly Func<ChoiceDialog, bool> _confirm;

        /// <param name="icon">Key of a geometry in Theme.xaml, e.g. "ExportIcon".</param>
        /// <param name="warning">What the checked items would replace; empty if nothing. Null if there is never a warning.</param>
        /// <param name="confirm">Does the work. If the result is false, the popup stays open: set <see cref="ErrorText"/> or, if a file dialog was canceled, nothing.</param>
        public ChoiceDialog(FrameworkElement owner, string icon, ChoiceTexts texts, IEnumerable<ChoiceItem> items, Func<IList<ChoiceItem>, string> warning, Func<ChoiceDialog, bool> confirm)
            : this(owner, icon, texts)
        {
            _items.AddRange(items);
            _warning = warning;
            _confirm = confirm;
            Choices.ItemsSource = _items;
            Update();
        }

        /// <summary>Message with OK only.</summary>
        public ChoiceDialog(FrameworkElement owner, string icon, ChoiceTexts texts, bool isError)
            : this(owner, icon, texts)
        {
            Error.Text = isError ? texts.Message : "";
            Message.Visibility = isError ? Visibility.Collapsed : Visibility.Visible;
            Choices.Visibility = CancelButton.Visibility = Visibility.Collapsed;
            CancelButton.IsCancel = false;
            OkButton.IsCancel = true;
        }

        private ChoiceDialog(FrameworkElement owner, string icon, ChoiceTexts texts)
        {
            InitializeComponent();
            Symbol.Data = (Geometry)FindResource(icon);
            Title = Heading.Text = texts.Title;
            Message.Text = texts.Message;
            BackupBox.Content = texts.Backup;
            OkButton.Content = texts.Ok;
            CancelButton.Content = texts.Cancel;
            // The theme may only be set in the window of SimHub.
            foreach (var key in new[] { "BlackBrush", "WhiteBrush", "AccentColorBrush" })
            {
                var brush = owner.TryFindResource(key);
                if (brush != null) { Resources[key] = brush; }
            }
            Owner = GetWindow(owner);
        }

        public IList<ChoiceItem> Checked { get { return _items.Where(i => i.IsChecked).ToList(); } }

        /// <summary>A backup is offered and wanted: write it before anything is replaced.</summary>
        public bool WithBackup { get { return BackupArea.Visibility == Visibility.Visible && BackupBox.IsChecked == true; } }

        public string ErrorText { get { return Error.Text; } set { Error.Text = value ?? ""; } }

        private void Update()
        {
            Warning.Text = (_warning != null ? _warning(Checked) : null) ?? "";
            BackupArea.Visibility = Warning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            OkButton.IsEnabled = Checked.Count > 0;
            ErrorText = "";
        }

        private void Choice_Click(object sender, RoutedEventArgs e)
        {
            Update();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (_confirm != null)
            {
                ErrorText = "";
                if (!_confirm(this)) { return; }
            }
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Move(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) { DragMove(); }
        }
    }
}
