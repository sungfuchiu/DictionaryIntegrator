using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DictionaryIntegrator
{
    public partial class SettingForm : Form
    {
        public SettingForm()
        {
            InitializeComponent();
            try { tbxAPIKey.Text = Properties.Settings.Default.ReadNotionKey(); }
            catch { MessageBox.Show("無法讀取 Notion 金鑰，請重新輸入。"); }
            tbxDatabaseID.Text = Properties.Settings.Default.DatabaseId;
            try { tbxLearner.Text = Properties.Settings.Default.ReadLearnerKey(); }
            catch (Exception) { MessageBox.Show("無法讀取字典金鑰，請重新輸入。"); }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        private void btnConfirm_Click(object sender, EventArgs e)
        {
            var settings = Properties.Settings.Default;
            var key = tbxLearner.Text.Trim();
            if (key.Length > 0 && (key.Any(char.IsWhiteSpace) || key.Contains("://") ||
                key == tbxAPIKey.Text.Trim()))
            {
                MessageBox.Show("請只貼上 Learner’s Dictionary 的 API Key，不能使用 Notion 金鑰或網址。");
                return;
            }
            try
            {
                settings.SetLearnerKey(key);
                settings.SetNotionKey(tbxAPIKey.Text.Trim());
                settings.DatabaseId = tbxDatabaseID.Text.Trim();
                settings.Save();
                DialogResult = DialogResult.OK;
            }
            catch (Exception) { MessageBox.Show("設定儲存失敗，請檢查本機使用者設定。"); }
        }
    }
}
