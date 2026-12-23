namespace ImageManager
{
    partial class IMain
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        // P3-4: standard WinForms controls (were third-party editor controls); same layout, names and handlers.
        private void InitializeComponent()
        {
            this.SelectedFolderTextBox = new System.Windows.Forms.TextBox();
            this.BrowseButton = new System.Windows.Forms.Button();
            this.labelControl1 = new System.Windows.Forms.Label();
            this.SubFoldersCheckEdit = new System.Windows.Forms.CheckBox();
            this.labelControl2 = new System.Windows.Forms.Label();
            this.ConvertButton = new System.Windows.Forms.Button();
            this.progressBarControl1 = new System.Windows.Forms.ProgressBar();
            this.labelControl3 = new System.Windows.Forms.Label();
            this.ProgressLabel = new System.Windows.Forms.Label();
            this.CreaetLibrariesButton = new System.Windows.Forms.Button();
            this.FolderDialog = new System.Windows.Forms.FolderBrowserDialog();
            this.simpleButton1 = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // SelectedFolderTextBox
            // 
            this.SelectedFolderTextBox.Text = "C:\\Zircon Server\\Data Works\\Test";
            this.SelectedFolderTextBox.Location = new System.Drawing.Point(113, 12);
            this.SelectedFolderTextBox.Name = "SelectedFolderTextBox";
            this.SelectedFolderTextBox.Size = new System.Drawing.Size(158, 20);
            this.SelectedFolderTextBox.TabIndex = 1;
            // 
            // BrowseButton
            // 
            this.BrowseButton.Location = new System.Drawing.Point(273, 11);
            this.BrowseButton.Name = "BrowseButton";
            this.BrowseButton.Size = new System.Drawing.Size(24, 22);
            this.BrowseButton.TabIndex = 2;
            this.BrowseButton.Text = "...";
            this.BrowseButton.Click += new System.EventHandler(this.SelectedFolderButtonEdit_ButtonClick);
            // 
            // labelControl1
            // 
            this.labelControl1.AutoSize = true;
            this.labelControl1.Location = new System.Drawing.Point(41, 15);
            this.labelControl1.Name = "labelControl1";
            this.labelControl1.TabIndex = 2;
            this.labelControl1.Text = "Select Folder:";
            // 
            // SubFoldersCheckEdit
            // 
            this.SubFoldersCheckEdit.Location = new System.Drawing.Point(113, 38);
            this.SubFoldersCheckEdit.Name = "SubFoldersCheckEdit";
            this.SubFoldersCheckEdit.Size = new System.Drawing.Size(75, 19);
            this.SubFoldersCheckEdit.TabIndex = 3;
            // 
            // labelControl2
            // 
            this.labelControl2.AutoSize = true;
            this.labelControl2.Location = new System.Drawing.Point(12, 41);
            this.labelControl2.Name = "labelControl2";
            this.labelControl2.TabIndex = 4;
            this.labelControl2.Text = "Include SubFolders:";
            // 
            // ConvertButton
            // 
            this.ConvertButton.Location = new System.Drawing.Point(113, 63);
            this.ConvertButton.Name = "ConvertButton";
            this.ConvertButton.Size = new System.Drawing.Size(184, 23);
            this.ConvertButton.TabIndex = 5;
            this.ConvertButton.Text = "Convert Libraries";
            this.ConvertButton.Click += new System.EventHandler(this.ConvertLibrariesButton_Click);
            // 
            // progressBarControl1
            // 
            this.progressBarControl1.Location = new System.Drawing.Point(12, 152);
            this.progressBarControl1.Name = "progressBarControl1";
            this.progressBarControl1.Size = new System.Drawing.Size(297, 18);
            this.progressBarControl1.TabIndex = 6;
            // 
            // labelControl3
            // 
            this.labelControl3.AutoSize = true;
            this.labelControl3.Location = new System.Drawing.Point(12, 133);
            this.labelControl3.Name = "labelControl3";
            this.labelControl3.TabIndex = 7;
            this.labelControl3.Text = "Progress:";
            // 
            // ProgressLabel
            // 
            this.ProgressLabel.AutoSize = true;
            this.ProgressLabel.Location = new System.Drawing.Point(64, 133);
            this.ProgressLabel.Name = "ProgressLabel";
            this.ProgressLabel.TabIndex = 8;
            this.ProgressLabel.Text = "<None>";
            // 
            // CreaetLibrariesButton
            // 
            this.CreaetLibrariesButton.Location = new System.Drawing.Point(113, 92);
            this.CreaetLibrariesButton.Name = "CreaetLibrariesButton";
            this.CreaetLibrariesButton.Size = new System.Drawing.Size(184, 23);
            this.CreaetLibrariesButton.TabIndex = 0;
            this.CreaetLibrariesButton.Text = "Create Libraries";
            this.CreaetLibrariesButton.Click += new System.EventHandler(this.CreaetLibrariesButton_Click);
            // 
            // FolderDialog
            // 
            this.FolderDialog.SelectedPath = "C:\\Zircon Server\\Data Works\\Test";
            // 
            // simpleButton1
            // 
            this.simpleButton1.Location = new System.Drawing.Point(32, 92);
            this.simpleButton1.Name = "simpleButton1";
            this.simpleButton1.Size = new System.Drawing.Size(75, 23);
            this.simpleButton1.TabIndex = 9;
            this.simpleButton1.Text = "simpleButton1";
            this.simpleButton1.Click += new System.EventHandler(this.simpleButton1_Click);
            // 
            // IMain
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(321, 182);
            this.Controls.Add(this.simpleButton1);
            this.Controls.Add(this.ProgressLabel);
            this.Controls.Add(this.labelControl3);
            this.Controls.Add(this.progressBarControl1);
            this.Controls.Add(this.ConvertButton);
            this.Controls.Add(this.labelControl2);
            this.Controls.Add(this.SubFoldersCheckEdit);
            this.Controls.Add(this.labelControl1);
            this.Controls.Add(this.BrowseButton);
            this.Controls.Add(this.SelectedFolderTextBox);
            this.Controls.Add(this.CreaetLibrariesButton);
            this.Name = "IMain";
            this.Text = "Image Manager";
            this.Load += new System.EventHandler(this.IMain_Load);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.TextBox SelectedFolderTextBox;
        private System.Windows.Forms.Button BrowseButton;
        private System.Windows.Forms.Label labelControl1;
        private System.Windows.Forms.CheckBox SubFoldersCheckEdit;
        private System.Windows.Forms.Label labelControl2;
        private System.Windows.Forms.Button ConvertButton;
        private System.Windows.Forms.ProgressBar progressBarControl1;
        private System.Windows.Forms.Label labelControl3;
        private System.Windows.Forms.Label ProgressLabel;
        private System.Windows.Forms.Button CreaetLibrariesButton;
        private System.Windows.Forms.FolderBrowserDialog FolderDialog;
        private System.Windows.Forms.Button simpleButton1;
    }
}
