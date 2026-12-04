using System;
using System.Windows.Forms;

namespace WinFormsDemo
{
    public partial class LoginForm : Form
    {
        private readonly UserService _userService = new UserService();
        private int _failCount;

        public LoginForm()
        {
            InitializeComponent();
        }

        private void btnLogin_Click(object sender, EventArgs e)
        {
            string user = txtUser.Text.Trim();
            string pwd = txtPwd.Text;

            if (string.IsNullOrEmpty(user))
            {
                MessageBox.Show("请输入用户名");
                return;
            }
            if (string.IsNullOrEmpty(pwd))
            {
                MessageBox.Show("请输入密码");
                return;
            }

            var account = _userService.FindByLoginName(user);
            if (account == null)
            {
                MessageBox.Show("用户不存在");
                return;
            }

            if (account.Password != pwd)
            {
                _failCount++;
                if (_failCount >= 3)
                {
                    _userService.LockAccount(account.Id);
                    MessageBox.Show("连续三次密码错误，账号已锁定");
                }
                else
                {
                    MessageBox.Show("密码错误，还可尝试 " + (3 - _failCount) + " 次");
                }
                return;
            }

            _failCount = 0;
            _userService.UpdateLastLogin(account.Id, DateTime.Now);

            var main = new MainForm(account);
            main.Show();
            this.Hide();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.Close();
        }
    }
}