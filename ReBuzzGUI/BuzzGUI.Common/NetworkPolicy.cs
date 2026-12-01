using System.Windows;

namespace BuzzGUI.Common
{
    /// <summary>
    /// Single gate for everything in ReBuzz that would go to the internet
    /// (update check, machine database download, online machine search).
    /// Network access is off unless the user enables "AllowNetworkAccess" in the general settings.
    /// </summary>
    public static class NetworkPolicy
    {
        public static bool IsAllowed
        {
            get
            {
                try
                {
                    return Global.GeneralSettings.AllowNetworkAccess;
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>Returns true if allowed; otherwise tells the user why nothing happens and returns false.</summary>
        public static bool CheckAllowed(string what)
        {
            if (IsAllowed)
                return true;

            Accessibility.ScreenReader.Announce(what + " needs internet access, which is turned off");
            MessageBox.Show(what + " needs internet access.\n\nNetwork access is turned off. You can enable \"AllowNetworkAccess\" in Preferences, General settings.",
                "ReBuzz", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
    }
}
