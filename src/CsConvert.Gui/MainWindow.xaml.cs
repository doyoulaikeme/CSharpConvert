using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CsConvert.Ai;
using CsConvert.Analysis;
using CsConvert.Generation;
using CsConvert.Gui.Ui;
using CsConvert.Ir;
using CsConvert.Verify;
using WinForms = System.Windows.Forms;

namespace CsConvert.Gui
{
    public partial class MainWindow : Window
    {
        private bool _busy;
        private DispatcherTimer _toastTimer;

        private static readonly Color OkColor = (Color)ColorConverter.ConvertFromString("#12A150");
        private static readonly Color WarnColor = (Color)ColorConverter.ConvertFromString("#E0A800");
        private static readonly Color ErrColor = (Color)ColorConverter.ConvertFromString("#E5484D");
        private static readonly Color IdleColor = (Color)ColorConverter.ConvertFromString("#9AA4B2");
        private static readonly Color BusyColor = (Color)ColorConverter.ConvertFromString("#2F6FEB");

        public MainWindow()
        {
            InitializeComponent();
            Log("CSharpConvert 已启动，按 1-2-3-4 顺序执行");
            Loaded += (s, e) => LoadSettingsIntoUi();
            StateChanged += (s, e) => SyncChrome();
        }

        // ---------- 窗口外壳 ----------

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x; public int y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left; public int top; public int right; public int bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr handle = new WindowInteropHelper(this).Handle;
            HwndSource source = HwndSource.FromHwnd(handle);
            if (source != null) source.AddHook(WndProc);
        }

        /// <summary>无边框窗口默认会把工作区算错（盖住任务栏），这里按显示器工作区修正最大化尺寸。</summary>
        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_GETMINMAXINFO = 0x0024;
            if (msg == WM_GETMINMAXINFO)
            {
                IntPtr monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                if (monitor != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        var mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                        mmi.ptMaxPosition.x = info.rcWork.left - info.rcMonitor.left;
                        mmi.ptMaxPosition.y = info.rcWork.top - info.rcMonitor.top;
                        mmi.ptMaxSize.x = info.rcWork.right - info.rcWork.left;
                        mmi.ptMaxSize.y = info.rcWork.bottom - info.rcWork.top;
                        mmi.ptMaxTrackSize.x = mmi.ptMaxSize.x;
                        mmi.ptMaxTrackSize.y = mmi.ptMaxSize.y;
                        Marshal.StructureToPtr(mmi, lParam, true);
                        handled = true;
                    }
                }
            }
            return IntPtr.Zero;
        }

        private void SyncChrome()
        {
            bool max = WindowState == WindowState.Maximized;
            RootBorder.Margin = new Thickness(0);
            if (MaxGlyph != null)
            {
                MaxGlyph.Data = Geometry.Parse(max
                    ? "M0.5,2.5 L7.5,2.5 L7.5,9.5 L0.5,9.5 Z M2.5,2.5 L2.5,0.5 L9.5,0.5 L9.5,7.5 L7.5,7.5"
                    : "M0.5,0.5 L9.5,0.5 L9.5,9.5 L0.5,9.5 Z");
            }
        }

        private void OnMinimize(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void OnMaximize(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void OnClose(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                if (!MessageDialog.Confirm(this, "正在执行任务", "当前有任务在跑，确定要关闭吗？未完成的产物可能不完整。", "关闭"))
                    return;
            }
            Close();
        }

        // ---------- 基础 ----------

        private void Log(string message)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<string>(Log), message);
                return;
            }
            var paragraph = new System.Windows.Documents.Paragraph(
                new System.Windows.Documents.Run(DateTime.Now.ToString("HH:mm:ss") + "  " + message))
            {
                Margin = new Thickness(0),
                LineHeight = 18,
                LineStackingStrategy = System.Windows.LineStackingStrategy.BlockLineHeight
            };
            TxtLog.Document.Blocks.Add(paragraph);
            TxtLog.ScrollToEnd();
        }

        private void SetBusy(bool busy, string status)
        {
            _busy = busy;
            BtnScan.IsEnabled = BtnGen.IsEnabled = BtnTranslate.IsEnabled = BtnVerify.IsEnabled = !busy;
            Bar.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
            Bar.IsIndeterminate = busy;
            TxtBusy.Text = busy ? "执行中…" : string.Empty;
            SetStatus(status, busy ? BusyColor : IdleColor);
        }

        private void SetStatus(string text, Color color)
        {
            TxtStatus.Text = text;
            StatusDot.Fill = new SolidColorBrush(color);
        }

        /// <summary>右上角轻提示，不打断操作。</summary>
        private void Toast(string text, Color color)
        {
            ToastText.Text = text;
            ToastDot.Fill = new SolidColorBrush(color);
            ToastHost.Visibility = Visibility.Visible;

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180));
            ToastHost.BeginAnimation(OpacityProperty, fadeIn);

            if (_toastTimer == null)
            {
                _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
                _toastTimer.Tick += (s, e) =>
                {
                    _toastTimer.Stop();
                    var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260));
                    fadeOut.Completed += (s2, e2) => ToastHost.Visibility = Visibility.Collapsed;
                    ToastHost.BeginAnimation(OpacityProperty, fadeOut);
                };
            }
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void Fail(string title, string message)
        {
            Log(title + "：" + message);
            MessageDialog.Show(this, title, message, DialogKind.Error);
        }

        private static string TagOf(ComboBox box)
        {
            var item = box.SelectedItem as ComboBoxItem;
            return item != null ? (string)item.Tag : null;
        }

        private static void SelectTag(ComboBox box, string tag)
        {
            foreach (object obj in box.Items)
            {
                var item = obj as ComboBoxItem;
                if (item != null && string.Equals((string)item.Tag, tag, StringComparison.OrdinalIgnoreCase))
                {
                    box.SelectedItem = item;
                    return;
                }
            }
        }

        private void LoadSettingsIntoUi()
        {
            AiSettings cfg = AiSettings.Load();
            SelectTag(CmbProvider, cfg.Provider);
            if (CmbProvider.SelectedItem == null) SelectTag(CmbProvider, "custom");
            TxtBaseUrl.Text = cfg.BaseUrl;
            TxtModel.Text = cfg.Model;
            TxtKey.Password = cfg.ApiKey;
            Log("配置：" + AiSettings.ConfigPath);
            Log("模型：" + cfg.Provider + " / " + cfg.Model + "（Key " + cfg.MaskedKey() + "）");
        }

        private AiSettings ReadSettingsFromUi()
        {
            var cfg = new AiSettings
            {
                Provider = TagOf(CmbProvider) ?? "custom",
                BaseUrl = TxtBaseUrl.Text.Trim(),
                Model = TxtModel.Text.Trim(),
                ApiKey = TxtKey.Password
            };
            return cfg;
        }

        // ---------- 选择目录 ----------

        private void OnBrowseSource(object sender, RoutedEventArgs e)
        {
            string dir = PickFolder(TxtSource.Text);
            if (dir != null) TxtSource.Text = dir;
        }

        private void OnBrowseOut(object sender, RoutedEventArgs e)
        {
            string dir = PickFolder(TxtOut.Text);
            if (dir != null) TxtOut.Text = dir;
        }

        private string PickFolder(string current)
        {
            using (var dlg = new WinForms.FolderBrowserDialog())
            {
                dlg.Description = "选择目录";
                if (Directory.Exists(current)) dlg.SelectedPath = current;
                return dlg.ShowDialog() == WinForms.DialogResult.OK ? dlg.SelectedPath : null;
            }
        }

        // ---------- ① 扫描 ----------

        private async void OnScan(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string src = TxtSource.Text.Trim();
            if (!Directory.Exists(src))
            {
                Fail("源工程不存在", "路径不是有效目录：\n" + src + "\n\n请确认选的是 .sln / .csproj 所在目录。");
                return;
            }

            SetBusy(true, "扫描中…");
            try
            {
                ProjectIr ir = await Task.Run(() => new ProjectLoader().Load(src));

                string outDir = TxtOut.Text.Trim();
                Directory.CreateDirectory(outDir);
                string irFile = Path.Combine(outDir, "project-ir.json");
                string json = JsonSerializer.Serialize(ir, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.WriteAllText(irFile, json, new UTF8Encoding(false));

                Log("源工程：" + ir.ProjectName + "（" + ir.Type + "）");
                Log("页面/窗体：" + ir.Pages.Count + "，事件：" + ir.Pages.Sum(p => p.Actions.Count)
                    + "，接口：" + ir.Apis.Count + "，内联 SQL：" + ir.Sqls.Count);
                Log("服务类：" + ir.Services.Count + "，模型类：" + ir.Models.Count
                    + "，专有能力项：" + ir.Unsupported.Count);

                foreach (PageSpec p in ir.Pages)
                    Log("  [页面] " + p.Name + "  " + p.Title + "  事件 " + p.Actions.Count);
                foreach (ApiSpec a in ir.Apis)
                    Log("  [接口] " + a.HttpMethod + " " + a.Route + "  -> " + a.Controller + "." + a.Method);
                foreach (UnsupportedSpec u in ir.Unsupported)
                    Log("  [" + (u.Decision == "Replace" ? "已替换" : "人工") + "] " + u.Kind + " -> " + u.Name
                        + (string.IsNullOrWhiteSpace(u.Target) || u.Target == "—" ? string.Empty : "（" + u.Target + "）"));

                Log("IR 已写入：" + irFile);
                SetBusy(false, "扫描完成");
                Toast("扫描完成：" + ir.Pages.Count + " 个页面 / " + ir.Sqls.Count + " 条 SQL", OkColor);
            }
            catch (Exception ex)
            {
                SetBusy(false, "扫描失败");
                SetStatus("扫描失败", ErrColor);
                Fail("扫描失败", ex.Message);
            }
        }

        // ---------- ② 生成 ----------

        private async void OnGenerate(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string src = TxtSource.Text.Trim();
            string outDir = TxtOut.Text.Trim();
            string stackKey = TagOf(CmbStack) ?? "java8";
            string pkg = TxtPackage.Text.Trim();

            SetBusy(true, "生成中…");
            try
            {
                int fileCount = 0;
                string report = await Task.Run(() =>
                {
                    ProjectIr ir = new ProjectLoader().Load(src);
                    if (ir.Pages.Count == 0 && ir.Apis.Count == 0)
                        throw new InvalidOperationException("没有找到可转换的页面或接口，确认路径下是 WinForms / WPF / ASP.NET 工程");

                    StackProfile stack = StackProfile.Resolve(stackKey);
                    GenerationResult gen = new SpringBootGenerator().Generate(ir, stack, outDir, pkg);
                    fileCount = gen.Files.Count;
                    Log("目标栈：" + stack.Name);
                    Log("生成 " + gen.Files.Count + " 个文件 -> " + gen.OutDir);
                    foreach (string w in gen.Warnings) Log("提示：" + w);
                    Log("待翻译方法：" + (ir.Pages.Sum(p => p.Actions.Count) + ir.Apis.Count
                        + ir.Services.Sum(s => s.Methods.Count)));
                    return new ReportWriter().Write(ir, gen, Path.Combine(outDir, "reports"));
                });

                Log("迁移报告：" + report);
                SetBusy(false, "生成完成，可以执行 AI 翻译");
                Toast("已生成 " + fileCount + " 个文件", OkColor);
            }
            catch (Exception ex)
            {
                SetBusy(false, "生成失败");
                SetStatus("生成失败", ErrColor);
                Fail("生成失败", ex.Message);
            }
        }

        // ---------- ③ 翻译 ----------

        private async void OnTranslate(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string outDir = TxtOut.Text.Trim();
            if (!File.Exists(Path.Combine(outDir, "pom.xml")))
            {
                MessageDialog.Show(this, "还没有骨架",
                    "输出目录里没有 pom.xml。\n请先执行「② 生成骨架」，再让模型翻译业务方法。", DialogKind.Warning);
                return;
            }

            AiSettings cfg = ReadSettingsFromUi();
            SetBusy(true, "翻译中…");
            Log("模型：" + cfg.Provider + " / " + cfg.Model + " @ " + cfg.NormalizedBaseUrl());
            Log("Key：" + cfg.MaskedKey());

            try
            {
                var translator = new CodeTranslator { Log = Log };
                string stackLabel = cfg.Provider == null ? "Spring Boot" : "Spring Boot " + (TagOf(CmbStack) == "java17" ? "3.x" : "2.7");
                TranslateReport report = await translator.RunAsync(outDir, cfg, stackLabel, null, CancellationToken.None);

                string logFile = Path.Combine(outDir, "reports", "ai_translate_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".md");
                Directory.CreateDirectory(Path.GetDirectoryName(logFile));
                int autoCount = report.RuleTranslated + report.SqlTranslated + report.UiMoved;
                int doneCount = autoCount + report.Translated;
                int rate = report.Total == 0 ? 0 : (int)Math.Round(doneCount * 100.0 / report.Total);
                File.WriteAllText(logFile,
                    "# AI 翻译记录\n\n- 总数：" + report.Total + "\n- 规则转译：" + report.RuleTranslated
                    + "\n- SQL 规则：" + report.SqlTranslated + "\n- 事件转前端：" + report.UiMoved + "\n- 模型翻译：" + report.Translated
                    + "\n- 失败：" + report.Failed + "\n- 自动翻译率：" + rate + "%\n\n```\n"
                    + string.Join("\n", report.Details) + "\n```\n",
                    new UTF8Encoding(false));

                Log("完成：规则 " + report.RuleTranslated + " / SQL " + report.SqlTranslated + " / 前端 " + report.UiMoved
                    + " / 模型 " + report.Translated + " / 失败 " + report.Failed + " / 共 " + report.Total);
                Log("自动翻译率：" + rate + "%（" + doneCount + "/" + report.Total + "），其中 " + autoCount + " 个未花 token");
                Log("记录：" + logFile);

                SetBusy(true, "编译校验中…");
                VerifyResult vr = await Task.Run(() => new JavaVerifier().Verify(outDir, 240));
                if (vr.Ran && !vr.Success)
                {
                    Log("编译没通过，开始自愈（最多 2 轮）…");
                    var fixer = new CompileFixer { Log = Log };
                    FixReport fr = await fixer.RunAsync(outDir, cfg, 2, CancellationToken.None);
                    foreach (string d in fr.Details) Log("  " + d);
                    Log(fr.Compiled
                        ? "自愈完成：编译通过，重写 " + fr.FilesFixed + " 个文件"
                        : "自愈后仍未通过，错误见 reports\\compile_errors.txt");
                    if (!fr.Compiled)
                        File.WriteAllText(Path.Combine(outDir, "reports", "compile_errors.txt"),
                            string.Join("\n", fr.Details), new UTF8Encoding(false));
                }
                else if (vr.Ran)
                {
                    Log("编译校验：通过");
                }

                SetBusy(false, report.Failed > 0 ? "翻译有失败项" : "翻译完成");
                if (report.Failed > 0)
                {
                    SetStatus("翻译完成，有 " + report.Failed + " 个方法失败", WarnColor);
                    Toast("翻译完成，失败 " + report.Failed + " 个方法", WarnColor);
                }
                else
                {
                    Toast("翻译完成：" + report.Translated + " 个方法", OkColor);
                }
            }
            catch (Exception ex)
            {
                SetBusy(false, "翻译失败");
                SetStatus("翻译失败", ErrColor);
                Fail("翻译失败", ex.Message);
            }
        }

        // ---------- ④ 校验 ----------

        private async void OnVerify(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string outDir = TxtOut.Text.Trim();

            SetBusy(true, "编译校验中…");
            try
            {
                VerifyResult r = await Task.Run(() => new JavaVerifier().Verify(outDir, 300));
                if (!r.Ran)
                {
                    Log(r.Output);
                    SetBusy(false, "未执行编译");
                    Toast("没能启动 Maven，检查 JDK / MAVEN_HOME", WarnColor);
                }
                else
                {
                    Log((r.Success ? "编译通过" : "编译失败") + "（exit " + r.ExitCode + "）");
                    Log(r.Output);
                    SetBusy(false, r.Success ? "编译通过" : "编译失败");
                    if (r.Success) Toast("编译通过", OkColor);
                    else
                    {
                        SetStatus("编译失败", ErrColor);
                        Toast("编译失败，详见日志与 compile_errors.txt", ErrColor);
                    }
                }
            }
            catch (Exception ex)
            {
                SetBusy(false, "校验失败");
                SetStatus("校验失败", ErrColor);
                Fail("校验失败", ex.Message);
            }
        }

        // ---------- AI 配置 ----------

        private void OnProviderChanged(object sender, SelectionChangedEventArgs e)
        {
            string tag = TagOf(CmbProvider);
            if (tag == null) return;
            string preset;
            if (AiSettings.Presets.TryGetValue(tag, out preset) && !string.IsNullOrWhiteSpace(preset))
                TxtBaseUrl.Text = preset;
        }

        private void OnSaveSettings(object sender, RoutedEventArgs e)
        {
            try
            {
                AiSettings cfg = ReadSettingsFromUi();
                cfg.Save();
                Log("配置已保存：" + AiSettings.ConfigPath + "（Key 已 DPAPI 加密）");
                SetStatus("配置已保存", OkColor);
                Toast("配置已保存，Key 已加密落盘", OkColor);
            }
            catch (Exception ex)
            {
                Fail("保存失败", ex.Message);
            }
        }

        private async void OnTestConnection(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            AiSettings cfg = ReadSettingsFromUi();

            SetBusy(true, "测试连接…");
            try
            {
                string reply = await Task.Run(() =>
                {
                    using (var client = new AiClient(cfg))
                    {
                        Log("请求 " + client.Endpoint);
                        return client.ChatAsync(new List<ChatMessage>
                        {
                            new ChatMessage("system", "你是一个连通性测试助手。"),
                            new ChatMessage("user", "只回复两个字：连通")
                        }, CancellationToken.None).GetAwaiter().GetResult();
                    }
                });
                Log("返回：" + (reply ?? string.Empty).Trim());
                SetBusy(false, "连接正常");
                Toast("连接正常，模型已响应", OkColor);
            }
            catch (Exception ex)
            {
                SetBusy(false, "连接失败");
                SetStatus("连接失败", ErrColor);
                Fail("连接失败", ex.Message);
            }
        }

        private void OnOpenOut(object sender, RoutedEventArgs e)
        {
            string outDir = TxtOut.Text.Trim();
            if (!Directory.Exists(outDir))
            {
                MessageDialog.Show(this, "目录还不存在", "输出目录尚未创建：\n" + outDir + "\n\n先扫描或生成一次，目录就会自动建好。", DialogKind.Warning);
                return;
            }
            Process.Start("explorer.exe", outDir);
        }

        // ---------- 日志工具 ----------

        private void OnClearLog(object sender, RoutedEventArgs e)
        {
            TxtLog.Document.Blocks.Clear();
            Toast("日志已清空", IdleColor);
        }

        private void OnCopyLog(object sender, RoutedEventArgs e)
        {
            string text = LogText();
            if (string.IsNullOrWhiteSpace(text))
            {
                Toast("日志是空的", IdleColor);
                return;
            }
            Clipboard.SetText(text);
            Toast("日志已复制到剪贴板", OkColor);
        }

        private string LogText()
        {
            var range = new System.Windows.Documents.TextRange(TxtLog.Document.ContentStart, TxtLog.Document.ContentEnd);
            return range.Text;
        }
    }
}