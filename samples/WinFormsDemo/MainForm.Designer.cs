namespace WinFormsDemo
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;
        private System.Windows.Forms.Label lblWelcome;
        private System.Windows.Forms.DataGridView gridLocked;
        private System.Windows.Forms.Button btnRefresh;
        private System.Windows.Forms.Button btnUnlock;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.lblWelcome = new System.Windows.Forms.Label();
            this.gridLocked = new System.Windows.Forms.DataGridView();
            this.btnRefresh = new System.Windows.Forms.Button();
            this.btnUnlock = new System.Windows.Forms.Button();
            // 
            // lblWelcome
            // 
            this.lblWelcome.AutoSize = true;
            this.lblWelcome.Location = new System.Drawing.Point(20, 16);
            this.lblWelcome.Name = "lblWelcome";
            this.lblWelcome.Text = "欢迎";
            // 
            // gridLocked
            // 
            this.gridLocked.Location = new System.Drawing.Point(20, 50);
            this.gridLocked.Name = "gridLocked";
            this.gridLocked.Size = new System.Drawing.Size(760, 380);
            this.gridLocked.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            new System.Windows.Forms.DataGridViewTextBoxColumn { HeaderText = "账号", DataPropertyName = "user_name", Name = "colUserName", Width = 160 },
            new System.Windows.Forms.DataGridViewTextBoxColumn { HeaderText = "姓名", DataPropertyName = "real_name", Name = "colRealName", Width = 160 },
            new System.Windows.Forms.DataGridViewTextBoxColumn { HeaderText = "锁定时间", DataPropertyName = "locked_at", Name = "colLockedAt", Width = 200 },
            new System.Windows.Forms.DataGridViewTextBoxColumn { HeaderText = "失败次数", DataPropertyName = "fail_count", Name = "colFailCount", Width = 100 }});
            // 
            // btnRefresh
            // 
            this.btnRefresh.Location = new System.Drawing.Point(20, 448);
            this.btnRefresh.Name = "btnRefresh";
            this.btnRefresh.Size = new System.Drawing.Size(90, 30);
            this.btnRefresh.Text = "刷新";
            this.btnRefresh.Click += new System.EventHandler(this.btnRefresh_Click);
            // 
            // btnUnlock
            // 
            this.btnUnlock.Location = new System.Drawing.Point(126, 448);
            this.btnUnlock.Name = "btnUnlock";
            this.btnUnlock.Size = new System.Drawing.Size(90, 30);
            this.btnUnlock.Text = "解锁所选";
            this.btnUnlock.Click += new System.EventHandler(this.btnUnlock_Click);
            // 
            // MainForm
            // 
            this.ClientSize = new System.Drawing.Size(800, 500);
            this.Controls.Add(this.btnUnlock);
            this.Controls.Add(this.btnRefresh);
            this.Controls.Add(this.gridLocked);
            this.Controls.Add(this.lblWelcome);
            this.Name = "MainForm";
            this.Text = "已锁定账号";
            this.ResumeLayout(false);
            this.PerformLayout();
        }
    }
}