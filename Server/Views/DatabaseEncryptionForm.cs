using Library.SystemModels;
using MirDB;
using Server.DBModels;
using Server.Envir;
using System;
using System.Reflection;
using System.Security.Cryptography;

namespace Server.Views
{
    public partial class DatabaseEncryptionForm : DevExpress.XtraEditors.XtraForm
    {
        public DatabaseEncryptionForm()
        {
            InitializeComponent();
        }

        private void DatabaseEncryptionForm_Load(object sender, EventArgs e)
        {
            chkEnabled.Checked = Config.EncryptionEnabled;
            txtEncryptionKey.Text = Config.EncryptionKey;
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            try
            {
                if (chkEnabled.Checked)
                {
                    var key = Convert.FromBase64String(txtEncryptionKey.Text);

                    if (key.Length != 32)
                        throw new Exception();
                }
            }
            catch (Exception)
            {
                AlertControl.Show(this, "Validation", "Encryption key is not a valid base64", false);
                return;
            }

            // Session.Save skips unchanged files, so it left System.db unencrypted; DatabaseEncryption rewrites every
            // file, checks the result and restores a backup on failure. The game world must not be running.
            if (SEnvir.EnvirThread != null)
            {
                AlertControl.Show(this, "Encryption", "Stop the server before changing database encryption.", false);
                return;
            }

            byte[] oldKey = Config.EncryptionEnabled ? SEnvir.CryptoKey : null;
            byte[] newKey = chkEnabled.Checked ? Convert.FromBase64String(txtEncryptionKey.Text) : null;
            try
            {
                DatabaseEncryption.Rewrite(oldKey, newKey);
            }
            catch (Exception ex)
            {
                AlertControl.Show(this, "Encryption", "Rewriting the database failed; the previous files were restored. " + ex.Message, false);
                return;
            }

            Config.EncryptionEnabled = chkEnabled.Checked;
            Config.EncryptionKey = txtEncryptionKey.Text;
            SEnvir.CryptoKey = newKey;

            this.Close();
        }

        private void btnGenerateRandomKey_Click(object sender, EventArgs e)
        {
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                byte[] random = new byte[32];
                rng.GetBytes(random);
                txtEncryptionKey.Text = Convert.ToBase64String(random);
            }
        }
    }
}
