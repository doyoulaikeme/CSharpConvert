namespace ServiceDemo
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;
        private System.Windows.Forms.Label LblName;
        private System.Windows.Forms.TextBox TxtName;
        private System.Windows.Forms.Label LblPhone;
        private System.Windows.Forms.TextBox TxtPhone;
        private System.Windows.Forms.TextBox TxtMasked;
        private System.Windows.Forms.Button BtnMask;
        private System.Windows.Forms.Button BtnCheck;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null)) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.LblName = new System.Windows.Forms.Label();
            this.TxtName = new System.Windows.Forms.TextBox();
            this.LblPhone = new System.Windows.Forms.Label();
            this.TxtPhone = new System.Windows.Forms.TextBox();
            this.TxtMasked = new System.Windows.Forms.TextBox();
            this.BtnMask = new System.Windows.Forms.Button();
            this.BtnCheck = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // LblName
            this.LblName.AutoSize = true;
            this.LblName.Location = new System.Drawing.Point(24, 28);
            this.LblName.Name = "LblName";
            this.LblName.Text = "姓名";
            // TxtName
            this.TxtName.Location = new System.Drawing.Point(88, 24);
            this.TxtName.Name = "TxtName";
            this.TxtName.Size = new System.Drawing.Size(220, 23);
            // LblPhone
            this.LblPhone.AutoSize = true;
            this.LblPhone.Location = new System.Drawing.Point(24, 70);
            this.LblPhone.Name = "LblPhone";
            this.LblPhone.Text = "手机号";
            // TxtPhone
            this.TxtPhone.Location = new System.Drawing.Point(88, 66);
            this.TxtPhone.Name = "TxtPhone";
            this.TxtPhone.Size = new System.Drawing.Size(220, 23);
            // TxtMasked
            this.TxtMasked.Location = new System.Drawing.Point(88, 108);
            this.TxtMasked.Name = "TxtMasked";
            this.TxtMasked.Size = new System.Drawing.Size(220, 23);
            // BtnMask
            this.BtnMask.Location = new System.Drawing.Point(88, 148);
            this.BtnMask.Name = "BtnMask";
            this.BtnMask.Size = new System.Drawing.Size(100, 30);
            this.BtnMask.Text = "脱敏";
            this.BtnMask.Click += new System.EventHandler(this.BtnMask_Click);
            // BtnCheck
            this.BtnCheck.Location = new System.Drawing.Point(208, 148);
            this.BtnCheck.Name = "BtnCheck";
            this.BtnCheck.Size = new System.Drawing.Size(100, 30);
            this.BtnCheck.Text = "校验";
            this.BtnCheck.Click += new System.EventHandler(this.BtnCheck_Click);
            // MainForm
            this.ClientSize = new System.Drawing.Size(360, 210);
            this.Controls.Add(this.LblName);
            this.Controls.Add(this.TxtName);
            this.Controls.Add(this.LblPhone);
            this.Controls.Add(this.TxtPhone);
            this.Controls.Add(this.TxtMasked);
            this.Controls.Add(this.BtnMask);
            this.Controls.Add(this.BtnCheck);
            this.Name = "MainForm";
            this.Text = "服务类翻译演示";
            this.ResumeLayout(false);
        }
    }
}