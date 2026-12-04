using System;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;

namespace WinFormsDemo
{
    /// <summary>
    /// 遗留的打印逻辑：直接操作 Windows 打印队列。
    /// 迁移后由"浏览器打印页 + 服务端 PDF"替代（CsConvert 会生成对应代码）。
    /// </summary>
    public class AccountReport
    {
        private readonly PrintDocument _document = new PrintDocument();

        public AccountReport()
        {
            _document.DocumentName = "锁定账号清单";
            _document.PrintPage += OnPrintPage;
        }

        public void Print()
        {
            using (var preview = new PrintPreviewDialog())
            {
                preview.Document = _document;
                preview.ShowDialog();
            }
        }

        public void PrintDirect()
        {
            _document.Print();
        }

        private void OnPrintPage(object sender, PrintPageEventArgs e)
        {
            Graphics g = e.Graphics;
            var font = new Font("宋体", 10);
            int y = e.MarginBounds.Top;

            g.DrawString("锁定账号清单", new Font("宋体", 14), Brushes.Black, e.MarginBounds.Left, y);
            y += 30;
            g.DrawString("账号", font, Brushes.Black, e.MarginBounds.Left, y);
            g.DrawString("锁定时间", font, Brushes.Black, e.MarginBounds.Left + 200, y);
            y += 22;

            var service = new UserService();
            foreach (var account in service.QueryLocked(30))
            {
                g.DrawString(account.LoginName, font, Brushes.Black, e.MarginBounds.Left, y);
                g.DrawString(account.LastLoginAt.HasValue ? account.LastLoginAt.Value.ToString("yyyy-MM-dd HH:mm") : "-",
                    font, Brushes.Black, e.MarginBounds.Left + 200, y);
                y += 20;
                if (y > e.MarginBounds.Bottom - 20) break;
            }

            e.HasMorePages = false;
        }
    }
}