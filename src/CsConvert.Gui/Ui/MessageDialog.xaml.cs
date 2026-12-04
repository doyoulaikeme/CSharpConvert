using System.Windows;
using System.Windows.Media;

namespace CsConvert.Gui.Ui
{
    /// <summary>提示类型，决定图标与配色。</summary>
    public enum DialogKind
    {
        Info,
        Success,
        Warning,
        Error,
        Question
    }

    /// <summary>
    /// 统一的提示框：圆角卡片 + 彩色图标 + 主次按钮，替代系统 MessageBox。
    /// </summary>
    public partial class MessageDialog : Window
    {
        public MessageDialog()
        {
            InitializeComponent();
            MouseLeftButtonDown += (s, e) =>
            {
                if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
            };
            Loaded += (s, e) => BtnOk.Focus();
        }

        private void OnOk(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Apply(DialogKind kind)
        {
            string bg, fg, icon;
            switch (kind)
            {
                case DialogKind.Success:
                    bg = "#E8F7EE"; fg = "#12A150"; icon = "✓"; break;
                case DialogKind.Warning:
                    bg = "#FDF5E3"; fg = "#C98A00"; icon = "!"; break;
                case DialogKind.Error:
                    bg = "#FDECEC"; fg = "#E5484D"; icon = "!"; break;
                case DialogKind.Question:
                    bg = "#EAF1FE"; fg = "#2F6FEB"; icon = "?"; break;
                default:
                    bg = "#EAF1FE"; fg = "#2F6FEB"; icon = "i"; break;
            }
            IconHost.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bg));
            IconText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fg));
            IconText.Text = icon;
        }

        private static Window OwnerOrActive(Window owner)
        {
            return owner ?? Application.Current.MainWindow;
        }

        public static void Show(Window owner, string title, string message, DialogKind kind = DialogKind.Info)
        {
            var dlg = new MessageDialog { Owner = OwnerOrActive(owner) };
            dlg.Apply(kind);
            dlg.TitleText.Text = title;
            dlg.BodyText.Text = message;
            dlg.BtnOk.Content = "知道了";
            dlg.ShowDialog();
        }

        public static bool Confirm(Window owner, string title, string message, string okText = "确定")
        {
            var dlg = new MessageDialog { Owner = OwnerOrActive(owner) };
            dlg.Apply(DialogKind.Question);
            dlg.TitleText.Text = title;
            dlg.BodyText.Text = message;
            dlg.BtnOk.Content = okText;
            dlg.BtnCancel.Visibility = Visibility.Visible;
            return dlg.ShowDialog() == true;
        }
    }
}