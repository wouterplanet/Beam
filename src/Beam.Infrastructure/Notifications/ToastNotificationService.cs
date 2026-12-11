using Beam.Core.Platform;
using Beam.Core.Settings;
using Microsoft.Extensions.Logging;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Beam.Infrastructure.Notifications;

/// <summary>
/// Native Windows toast notifications (EXP-07) for an unpackaged app identified by <see cref="Shell.AppUserModel.Id"/>.
/// Info/success toasts honour the "show notifications" setting; warnings and errors are always shown.
/// </summary>
public sealed class ToastNotificationService : INotificationService
{
    private readonly SettingsService _settings;
    private readonly ILogger<ToastNotificationService> _logger;
    private ToastNotifier? _notifier;

    public ToastNotificationService(SettingsService settings, ILogger<ToastNotificationService> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public void Show(NotificationKind kind, string title, string message)
    {
        if (kind is NotificationKind.Info or NotificationKind.Success && !_settings.Current.ShowNotifications)
        {
            return;
        }

        try
        {
            var xml = new XmlDocument();
            var toast = xml.CreateElement("toast");
            xml.AppendChild(toast);
            var visual = xml.CreateElement("visual");
            toast.AppendChild(visual);
            var binding = xml.CreateElement("binding");
            binding.SetAttribute("template", "ToastGeneric");
            visual.AppendChild(binding);
            foreach (var text in new[] { title, message })
            {
                var element = xml.CreateElement("text");
                element.InnerText = text;
                binding.AppendChild(element);
            }

            if (kind is NotificationKind.Info or NotificationKind.Success)
            {
                var audio = xml.CreateElement("audio");
                audio.SetAttribute("silent", "true");
                toast.AppendChild(audio);
            }

            _notifier ??= ToastNotificationManager.CreateToastNotifier(Shell.AppUserModel.Id);
            _notifier.Show(new ToastNotification(xml) { ExpirationTime = DateTimeOffset.Now.AddMinutes(5) });
        }
        catch (Exception ex)
        {
            // Notifications are best-effort: never let them break an export.
            _logger.LogWarning(ex, "Showing a notification failed");
        }
    }
}
