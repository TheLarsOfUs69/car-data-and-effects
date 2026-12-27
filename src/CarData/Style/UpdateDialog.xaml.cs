using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;

namespace User.CarDataPlugin
{
    /// <summary>Texts of the update in the language of the plugin. {new}, {old} and {error} are replaced.</summary>
    public sealed class UpdateTexts
    {
        public string Title { get; set; } = "New Version";
        public string Offer { get; set; } = "Version {new} is available. Version {old} is installed.";
        public string Downloading { get; set; } = "Downloading";
        public string DownloadFailed { get; set; } = "The update could not be downloaded. Nothing was changed. {error}";
        public string ReadyTitle { get; set; } = "Install Update";
        public string Ready { get; set; } = "Version {new} has been downloaded. It will now be installed, then SimHub restarts.";
        public string InstallFailed { get; set; } = "The update could not be installed, the previous version is still in place. {error}";
        public string RestartFailed { get; set; } = "Version {new} is installed. SimHub could not be restarted automatically, please restart it yourself.";
        public string Ok { get; set; } = "OK";
        public string Cancel { get; set; } = "Cancel";
    }

    /// <summary>Popup of the update: either the offer with the release notes and the download, or a message with OK.</summary>
    public partial class UpdateDialog : Window
    {
        private readonly UpdateService _service;
        private readonly UpdateOffer _offer;
        private readonly UpdateTexts _texts;
        private CancellationTokenSource _download;

        private UpdateDialog(FrameworkElement owner, UpdateTexts texts, string title, string message)
        {
            InitializeComponent();
            _texts = texts;
            Title = Heading.Text = title;
            Message.Text = message;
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

        /// <summary>Offers the update; OK downloads it.</summary>
        internal UpdateDialog(FrameworkElement owner, UpdateTexts texts, UpdateService service)
            : this(owner, texts, texts.Title, Fill(texts.Offer, service, null))
        {
            _service = service;
            _offer = service.Offer;
            Notes.ItemsSource = _offer.Notes;
            ProgressText.Text = texts.Downloading;
        }

        /// <summary>Message with OK only.</summary>
        internal UpdateDialog(FrameworkElement owner, UpdateTexts texts, string title, string message, bool isError)
            : this(owner, texts, title, isError ? "" : message)
        {
            Error.Text = isError ? message : "";
            Message.Visibility = isError ? Visibility.Collapsed : Visibility.Visible;
            NotesArea.Visibility = CancelButton.Visibility = Visibility.Collapsed;
            OkButton.IsCancel = false;
        }

        /// <summary>Closed with OK.</summary>
        internal bool IsConfirmed { get; private set; }

        /// <summary>The checked download after OK.</summary>
        internal UpdatePackage Package { get; private set; }

        internal static string Fill(string text, UpdateService service, string error)
        {
            return text.Replace("{new}", service.Offer.Version.ToString()).Replace("{old}", service.Installed.ToString(3)).Replace("{error}", error ?? "");
        }

        private async void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (_service == null)
            {
                IsConfirmed = true;
                Close();
                return;
            }
            var download = _download = new CancellationTokenSource();
            OkButton.IsEnabled = false;
            Error.Text = "";
            Progress.Value = 0;
            ProgressArea.Visibility = Visibility.Visible;
            try
            {
                Package = await _service.DownloadAsync(_offer, new Progress<double>(v => Progress.Value = v), download.Token);
                if (download.IsCancellationRequested) { return; }
                IsConfirmed = true;
                Close();
            }
            catch (Exception ex)
            {
                if (download.IsCancellationRequested) { return; }
                Error.Text = Fill(_texts.DownloadFailed, _service, UpdateService.Describe(ex));
                ProgressArea.Visibility = Visibility.Collapsed;
                OkButton.IsEnabled = true;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            // Without OK, a running download is dropped.
            if (_download != null && !IsConfirmed) { _download.Cancel(); }
            base.OnClosed(e);
        }

        private void Move(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) { DragMove(); }
        }
    }

    /// <summary>The whole way from the click on "Update available" to the restart.</summary>
    public static class UpdateFlow
    {
        /// <param name="folder">Folder of SimHub.</param>
        public static void Run(FrameworkElement owner, UpdateService service, UpdateTexts texts, string folder)
        {
            Run(owner, service, texts, folder, service.RestartSimHub);
        }

        internal static void Run(FrameworkElement owner, UpdateService service, UpdateTexts texts, string folder, Func<bool> restart)
        {
            if (service.Offer == null) { return; }
            if (!service.IsInstalled)
            {
                var offer = new UpdateDialog(owner, texts, service);
                offer.ShowDialog();
                if (!offer.IsConfirmed) { return; }

                if (!Tell(owner, texts, texts.ReadyTitle, UpdateDialog.Fill(texts.Ready, service, null), false)) { return; }
                try { service.Install(offer.Package, folder); }
                catch (Exception ex)
                {
                    Tell(owner, texts, texts.ReadyTitle, UpdateDialog.Fill(texts.InstallFailed, service, ex.Message), true);
                    return;
                }
            }
            if (!restart()) { Tell(owner, texts, texts.ReadyTitle, UpdateDialog.Fill(texts.RestartFailed, service, null), false); }
        }

        private static bool Tell(FrameworkElement owner, UpdateTexts texts, string title, string message, bool isError)
        {
            var dialog = new UpdateDialog(owner, texts, title, message, isError);
            dialog.ShowDialog();
            return dialog.IsConfirmed;
        }
    }
}
