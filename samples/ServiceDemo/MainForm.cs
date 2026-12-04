using System;
using System.Windows.Forms;

namespace ServiceDemo
{
    public partial class MainForm : Form
    {
        private readonly BillingService _service = new BillingService();

        public MainForm()
        {
            InitializeComponent();
        }

        private void BtnMask_Click(object sender, EventArgs e)
        {
            try
            {
                TxtMasked.Text = _service.MaskName(TxtName.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "提示");
            }
        }

        private void BtnCheck_Click(object sender, EventArgs e)
        {
            bool ok = _service.IsValidPhone(TxtPhone.Text);
            TxtMasked.Text = ok ? "手机号合法" : "手机号不合法";
        }
    }
}