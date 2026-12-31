// Shortened from MonoShare, Notification.cs.
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Monoeq;

static class Notification
{
    const string AppId = "Fridoodle.monoeq";

    /// <summary>Shows a Windows notification, which stays after the program has ended.</summary>
    public static void Show(string title, string text)
    {
        try
        {
            // A program without an installer package needs this name before Windows shows its notifications.
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId))
            {
                key.SetValue("DisplayName", "monoeq");
                key.SetValue("IconUri", Path.Combine(AppContext.BaseDirectory, "monoeq.png"));
            }
            var content = new XmlDocument();
            content.LoadXml("<toast><visual><binding template='ToastGeneric'><text/><text/></binding></visual><audio silent='true'/></toast>");
            var texts = content.GetElementsByTagName("text");
            texts[0].InnerText = title;
            texts[1].InnerText = text;
            ToastNotificationManager.CreateToastNotifier(AppId).Show(new ToastNotification(content) { Tag = "closed", ExpirationTime = DateTimeOffset.Now.AddMinutes(2) });
        }
        // Only information, and Windows reports a switched-off notification service in many ways.
        catch (Exception) { }
    }
}
