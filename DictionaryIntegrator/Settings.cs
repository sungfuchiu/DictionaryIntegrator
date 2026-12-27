#nullable disable
namespace DictionaryIntegrator.Properties {
    
    
    // This class allows you to handle specific events on the settings class:
    //  The SettingChanging event is raised before a setting's value is changed.
    //  The PropertyChanged event is raised after a setting's value is changed.
    //  The SettingsLoaded event is raised after the setting values are loaded.
    //  The SettingsSaving event is raised before the setting values are saved.
    internal sealed partial class Settings {
        [System.Configuration.UserScopedSetting]
        [System.Configuration.DefaultSettingValue("")]
        public string LearnerSecret
        {
            get => (string)this[nameof(LearnerSecret)];
            set => this[nameof(LearnerSecret)] = value;
        }

        public string ReadLearnerKey()
        {
            if (string.IsNullOrEmpty(LearnerSecret)) return "";
            var bytes = System.Security.Cryptography.ProtectedData.Unprotect(
                Convert.FromBase64String(LearnerSecret), null,
                System.Security.Cryptography.DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }

        public void SetLearnerKey(string key)
        {
            LearnerSecret = key.Length == 0 ? "" : Convert.ToBase64String(
                System.Security.Cryptography.ProtectedData.Protect(
                    System.Text.Encoding.UTF8.GetBytes(key), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }
        
        [System.Configuration.UserScopedSetting]
        [System.Configuration.DefaultSettingValue("")]
        public string NotionSecret
        {
            get => (string)this[nameof(NotionSecret)];
            set => this[nameof(NotionSecret)] = value;
        }

        public void SetNotionKey(string key)
        {
            NotionSecret = key.Length == 0 ? "" : Convert.ToBase64String(
                System.Security.Cryptography.ProtectedData.Protect(
                    System.Text.Encoding.UTF8.GetBytes(key), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser));
            ApiKey = "";
        }

        public string ReadNotionKey()
        {
            if (!string.IsNullOrWhiteSpace(ApiKey))
            {
                SetNotionKey(ApiKey.Trim());
                Save();
            }
            if (string.IsNullOrEmpty(NotionSecret)) return "";
            return System.Text.Encoding.UTF8.GetString(
                System.Security.Cryptography.ProtectedData.Unprotect(
                    Convert.FromBase64String(NotionSecret), null,
                    System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }

        public Settings() {
            // // To add event handlers for saving and changing settings, uncomment the lines below:
            //
            // this.SettingChanging += this.SettingChangingEventHandler;
            //
            // this.SettingsSaving += this.SettingsSavingEventHandler;
            //
        }
        
        private void SettingChangingEventHandler(object sender, System.Configuration.SettingChangingEventArgs e) {
            // Add code to handle the SettingChangingEvent event here.
        }
        
        private void SettingsSavingEventHandler(object sender, System.ComponentModel.CancelEventArgs e) {
            // Add code to handle the SettingsSaving event here.
        }
    }
}

