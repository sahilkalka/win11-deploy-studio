using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Win11DeployStudio.Models
{
    public class EditionInfo
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public double SizeGB { get; set; }
        public bool MatchesHost { get; set; }

        public string DisplayText
        {
            get
            {
                string tag = MatchesHost ? "  [Current Laptop]" : "";
                return string.Format("Index {0}: {1} ({2:F2} GB){3}", Index, Name, SizeGB, tag);
            }
        }
    }

    public class DebloatItem : INotifyPropertyChanged
    {
        private bool _isChecked;
        public string PackageName { get; set; }
        public string FriendlyName { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public bool IsCapability { get; set; }
        public bool DefaultDevChecked { get; set; }

        public bool IsChecked
        {
            get { return _isChecked; }
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    OnPropertyChanged("IsChecked");
                }
            }
        }

        public string DisplayLabel
        {
            get { return string.Format("[{0}] {1} ({2})", Category, FriendlyName, PackageName); }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string propName)
        {
            if (PropertyChanged != null)
            {
                PropertyChanged(this, new PropertyChangedEventArgs(propName));
            }
        }
    }

    public class StagedAppItem : INotifyPropertyChanged
    {
        private bool _isEnabled;
        private string _silentArgs;

        public string FileName { get; set; }
        public string FullPath { get; set; }
        public string Kind { get; set; }
        public bool IsOffice { get; set; }
        public bool IsChrome { get; set; }

        public bool IsEnabled
        {
            get { return _isEnabled; }
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    OnPropertyChanged("IsEnabled");
                }
            }
        }

        public string SilentArgs
        {
            get { return _silentArgs; }
            set
            {
                if (_silentArgs != value)
                {
                    _silentArgs = value;
                    OnPropertyChanged("SilentArgs");
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string propName)
        {
            if (PropertyChanged != null)
            {
                PropertyChanged(this, new PropertyChangedEventArgs(propName));
            }
        }
    }

    public class UsbDiskInfo
    {
        public int DiskNumber { get; set; }
        public string FriendlyName { get; set; }
        public double SizeGB { get; set; }
        public long SizeBytes { get; set; }
        public string PartitionStyle { get; set; }
        public string FileSystem { get; set; }
        public string DriveLetters { get; set; }
        public bool IsReadOnly { get; set; }

        public string DisplaySummary
        {
            get
            {
                return string.Format("Disk {0}: {1} | {2:F2} GB | {3} / {4} | Drives: {5}{6}",
                    DiskNumber, FriendlyName, SizeGB, PartitionStyle, FileSystem, DriveLetters,
                    IsReadOnly ? " [READ-ONLY]" : "");
            }
        }
    }

    public class IsoBuildConfig
    {
        public string SourceIsoPath { get; set; }
        public string OutputIsoPath { get; set; }
        public int TargetEditionIndex { get; set; }
        public string TargetEditionName { get; set; }
        public bool ExportSingleEdition { get; set; }

        public string DriverSourcePath { get; set; }
        public bool InjectInstallWimDrivers { get; set; }
        public bool InjectBootWimDrivers { get; set; }
        public bool ExcludeCodecUninstall { get; set; }
        public bool ProvisionDriverUwp { get; set; }
        public bool StageOEMDriverApps { get; set; }

        public List<StagedAppItem> StagedApps { get; set; }
        public string OfficeProductId { get; set; }
        public string OfficeChannel { get; set; }
        public string OfficeLanguage { get; set; }

        public bool RemoveEdge { get; set; }
        public bool SetChromeDefault { get; set; }
        public bool IncludeOemPostOobeBypass { get; set; }

        public List<string> DebloatPackageNames { get; set; }
        public List<string> DebloatCapabilityPatterns { get; set; }

        public bool ConfigureDownloadsFolder { get; set; }
        public string DownloadsFolderPath { get; set; }
        public bool ShowFileExtensionsAndHidden { get; set; }
        public bool EnableTaskbarEndTask { get; set; }
        public bool EnableDarkMode { get; set; }
        public bool SuppressConsumerBloat { get; set; }
        public bool BypassTpmAndRam { get; set; }
        public bool BypassMicrosoftAccount { get; set; }
        public bool DisableBitLocker { get; set; }
        public bool CleanupWorkAfterBuild { get; set; }
    }

    public class UsbFlashConfig
    {
        public int DiskNumber { get; set; }
        public string IsoPath { get; set; }
        public bool SecureBootMode { get; set; }
        public bool UseSingleFat32Split { get; set; }
        public bool FormatDrive { get; set; }
        public string VolumeLabel { get; set; }
        public int SplitSizeMB { get; set; }
        public bool PatchOobeBypassOnUsb { get; set; }
        public bool PatchTpmBypassOnUsb { get; set; }
        public bool PatchDisableBitLockerOnUsb { get; set; }
    }

    public class AppPresetSettings
    {
        public bool IsDarkTheme { get; set; }
        public List<string> RecentIsoPaths { get; set; }
        public string LastSourceIso { get; set; }
        public string LastOutputIso { get; set; }
        public string LastDriverPath { get; set; }
        public string LastAppFolder { get; set; }
        public string DownloadsFolder { get; set; }
        public string OfficeProductId { get; set; }
        public string OfficeChannel { get; set; }
        public string OfficeLanguage { get; set; }
        public bool ExportSingleEdition { get; set; }
        public bool RemoveEdge { get; set; }
        public bool SetChromeDefault { get; set; }
        public bool ShowFileExtAndHidden { get; set; }
        public bool EnableTaskbarEndTask { get; set; }
        public bool EnableDarkMode { get; set; }
        public bool SuppressConsumerBloat { get; set; }
        public bool BypassTpmAndRam { get; set; }
        public bool BypassMicrosoftAccount { get; set; }
        public bool DisableBitLocker { get; set; }
        public List<string> CheckedDebloatPackages { get; set; }
    }

    public static class DebloatCatalog
    {
        public static List<DebloatItem> CreateDefaultCatalog()
        {
            return new List<DebloatItem>
            {
                // Games & Xbox
                Item("Microsoft.MicrosoftSolitaireCollection", "Microsoft Solitaire Collection", "Games", "Casual card games", false, true),
                Item("Microsoft.GamingApp", "Xbox App", "Games", "Xbox PC gaming client", false, true),
                Item("Microsoft.GamingServices", "Gaming Services", "Games", "Xbox background gaming service", false, true),
                Item("Microsoft.Xbox.TCUI", "Xbox TCUI", "Games", "Xbox Live UI components", false, true),
                Item("Microsoft.XboxGamingOverlay", "Xbox Game Bar", "Games", "Win+G overlay", false, true),
                Item("Microsoft.XboxGameCallableUI", "Xbox Callable UI", "Games", "Xbox system dialog", false, true),
                Item("Microsoft.XboxIdentityProvider", "Xbox Identity Provider", "Games", "Xbox sign-in provider", false, true),
                Item("Microsoft.XboxSpeechToTextOverlay", "Xbox Speech-to-Text", "Games", "Game Bar voice overlay", false, true),

                // Bing, News & Widgets
                Item("Microsoft.BingNews", "MSN News", "Bing/Ads", "News reader app", false, true),
                Item("Microsoft.BingWeather", "MSN Weather", "Bing/Ads", "Weather app", false, true),
                Item("Microsoft.BingSearch", "Bing Web Search", "Bing/Ads", "Bing integration in Windows Search", false, true),
                Item("MicrosoftWindows.Client.WebExperience", "Widgets Board", "Bing/Ads", "Taskbar Widgets & MSN news feed", false, true),
                Item("Microsoft.WidgetsPlatformRuntime", "Widgets Runtime", "Bing/Ads", "Widgets host runtime", false, true),
                Item("Microsoft.StartExperiencesApp", "Start Experiences", "Bing/Ads", "Start Menu feed cards", false, true),

                // Consumer & Redundant Office
                Item("Clipchamp.Clipchamp", "Clipchamp", "Consumer", "Video editor app", false, true),
                Item("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Hub", "Consumer", "Office promo stub (redundant with OfficeSetup)", false, true),
                Item("Microsoft.OutlookForWindows", "New Outlook (Web)", "Consumer", "Web wrapper Outlook (redundant with M365)", false, true),
                Item("Microsoft.PowerAutomateDesktop", "Power Automate Desktop", "Consumer", "RPA automation app", false, true),
                Item("Microsoft.Todos", "Microsoft To Do", "Consumer", "Task list app", false, true),
                Item("Microsoft.GetHelp", "Get Help", "Consumer", "Microsoft support Troubleshooter", false, true),
                Item("Microsoft.WindowsFeedbackHub", "Feedback Hub", "Consumer", "Telemetry & feedback app", false, true),
                Item("Microsoft.WindowsMaps", "Windows Maps", "Consumer", "Offline maps app", false, true),
                Item("Microsoft.People", "People", "Consumer", "Contacts app", false, true),
                Item("Microsoft.YourPhone", "Phone Link", "Consumer", "Android/iOS phone sync", false, true),
                Item("MicrosoftWindows.CrossDevice", "Cross-Device Experience", "Consumer", "Phone Link background companion", false, true),
                Item("MicrosoftCorporationII.MicrosoftFamily", "Microsoft Family", "Consumer", "Parental safety app", false, true),
                Item("MicrosoftCorporationII.QuickAssist", "Quick Assist App", "Consumer", "Remote assistance Appx", false, true),
                Item("Microsoft.Windows.DevHome", "Dev Home (Deprecated)", "Consumer", "Deprecated dashboard app", false, true),

                // Media & Utilities
                Item("Microsoft.ZuneMusic", "Windows Media Player", "Media", "Audio/video player", false, true),
                Item("Microsoft.ZuneVideo", "Movies & TV", "Media", "Legacy video player", false, true),
                Item("Microsoft.WindowsSoundRecorder", "Sound Recorder", "Utilities", "Audio recording app", false, true),
                Item("Microsoft.MicrosoftStickyNotes", "Sticky Notes", "Utilities", "Desktop notes app", false, true),
                Item("Microsoft.WindowsAlarms", "Clock & Alarms", "Utilities", "Alarms/timer app", false, true),
                Item("Microsoft.WindowsCamera", "Windows Camera", "Utilities", "Inbox camera UI (Meet/Chrome still work)", false, true),

                // Optional (Unchecked by default in Dev Preset)
                Item("Microsoft.OneDriveSync", "OneDrive", "Optional", "Cloud storage sync (keep if using M365 1TB)", false, false),
                Item("MSTeams", "Microsoft Teams", "Optional", "Teams desktop client", false, false),

                // Windows Capabilities
                Item("App.Support.QuickAssist*", "Quick Assist Capability", "Capability", "OS capability package", true, true),
                Item("App.StepsRecorder*", "Steps Recorder Capability", "Capability", "Legacy PSR capability", true, true),
                Item("MathRecognizer*", "Math Input Recognizer", "Capability", "Math handwriting recognizer", true, true)
            };
        }

        private static DebloatItem Item(string pkg, string friendly, string cat, string desc, bool isCap, bool devDefault)
        {
            var d = new DebloatItem();
            d.PackageName = pkg;
            d.FriendlyName = friendly;
            d.Category = cat;
            d.Description = desc;
            d.IsCapability = isCap;
            d.DefaultDevChecked = devDefault;
            d.IsChecked = devDefault;
            return d;
        }
    }
}
