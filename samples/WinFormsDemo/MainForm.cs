using System;
using System.Windows.Forms;

namespace WinFormsDemo
{
    public partial class MainForm : Form
    {
        private readonly Account _account;
        private readonly UserService _userService = new UserService();

        public MainForm(Account account)
        {
            _account = account;
            InitializeComponent();
            lblWelcome.Text = "当前用户：" + account.LoginName;
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            var list = _userService.QueryLocked();
            gridLocked.DataSource = list;
            if (list.Count == 0)
            {
                MessageBox.Show("没有锁定的账号");
            }
        }

        private void btnUnlock_Click(object sender, EventArgs e)
        {
            if (gridLocked.CurrentRow == null)
            {
                MessageBox.Show("请先选择一行");
                return;
            }

            var row = (Account)gridLocked.CurrentRow.DataBoundItem;
            _userService.UnlockAccount(row.Id);
            gridLocked.DataSource = _userService.QueryLocked();
            MessageBox.Show("已解锁 " + row.LoginName);
        }
    }
}