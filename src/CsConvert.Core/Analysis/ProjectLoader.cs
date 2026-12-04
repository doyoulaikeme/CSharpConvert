using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CsConvert.Ir;

namespace CsConvert.Analysis
{
    /// <summary>
    /// 读工程：识别源项目类型，收集文件，调用对应适配器产出统一 IR。
    /// </summary>
    public class ProjectLoader
    {
        public ProjectIr Load(string path)
        {
            string root = Path.GetFullPath(path);
            if (File.Exists(root)) root = Path.GetDirectoryName(root);

            string csproj = Directory.GetFiles(root, "*.csproj", SearchOption.TopDirectoryOnly).FirstOrDefault();
            var ir = new ProjectIr
            {
                RootPath = root,
                ProjectName = csproj != null
                    ? Path.GetFileNameWithoutExtension(csproj)
                    : new DirectoryInfo(root).Name,
                Type = DetectType(csproj)
            };

            var files = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !IsBuildOutput(f))
                .ToList();
            var xamlFiles = Directory.GetFiles(root, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !IsBuildOutput(f))
                .ToList();
            var cshtmlFiles = Directory.GetFiles(root, "*.cshtml", SearchOption.AllDirectories)
                .Where(f => !IsBuildOutput(f))
                .ToList();

            if (ir.Type == SourceProjectType.WinForms)
            {
                new WinFormsAnalyzer().Analyze(ir, files);
            }
            else if (ir.Type == SourceProjectType.Wpf)
            {
                new WpfAnalyzer().Analyze(ir, xamlFiles, files);
            }
            else if (ir.Type == SourceProjectType.AspNetWebApi || ir.Type == SourceProjectType.AspNetMvc)
            {
                new AspNetAnalyzer().Analyze(ir, files, ir.Type == SourceProjectType.AspNetMvc);
            }
            else
            {
                // 类库或无法识别：退化为"按 Controller 特征扫描 + 业务类导出"
                new AspNetAnalyzer().Analyze(ir, files, false);
            }

            // ASP.NET Core 的 Minimal API 和 Razor 视图（.cshtml）在 Web 与 MVC 项目里都会出现
            new AspNetAnalyzer().CollectMinimalApis(ir, files);
            if (cshtmlFiles.Count > 0) new RazorAnalyzer().Analyze(ir, cshtmlFiles);

            new SqlExtractor().Extract(ir, files);
            DetectUnsupported(ir, files);
            DetectDuplicateRoutes(ir);
            return ir;
        }

        /// <summary>
        /// MVC 约定路由容易把多个 action 算成同一个地址（典型：Home/Index 与 Home/About 都当成 /api/home）。
        /// 同一个 动词+路由 出现多次就记成人工项，避免生成出编译不过的 Spring 映射。
        /// </summary>
        private static void DetectDuplicateRoutes(ProjectIr ir)
        {
            var groups = ir.Apis
                .Where(a => !string.IsNullOrWhiteSpace(a.Route))
                .GroupBy(a => (a.HttpMethod + " " + a.Route).ToLowerInvariant())
                .Where(g => g.Count() > 1);

            foreach (var g in groups)
            {
                ir.Unsupported.Add(new UnsupportedSpec
                {
                    Kind = "路由冲突",
                    Name = g.Key,
                    Reason = string.Join("、", g.Select(a => a.Controller + "." + a.Method)),
                    Decision = "Manual",
                    Note = "多个 action 落到同一 URL，需人工确认每个接口的真实地址后再改 Controller 映射"
                });
            }
        }

        private static bool IsBuildOutput(string file)
        {
            string lower = file.ToLowerInvariant();
            return lower.Contains("\\bin\\") || lower.Contains("\\obj\\") || lower.Contains("/bin/") || lower.Contains("/obj/");
        }

        private static SourceProjectType DetectType(string csproj)
        {
            if (csproj == null || !File.Exists(csproj)) return SourceProjectType.Unknown;
            string text = File.ReadAllText(csproj);

            if (Regex.IsMatch(text, @"<UseWPF>\s*true", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(text, @"PresentationFramework")) return SourceProjectType.Wpf;

            if (Regex.IsMatch(text, @"<UseWindowsForms>\s*true", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(text, @"System\.Windows\.Forms")) return SourceProjectType.WinForms;

            if (Regex.IsMatch(text, @"Sdk\s*=\s*""Microsoft\.NET\.Sdk\.Web""", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(text, @"Microsoft\.AspNetCore")) return SourceProjectType.AspNetWebApi;

            if (Regex.IsMatch(text, @"System\.Web\.Mvc", RegexOptions.IgnoreCase)) return SourceProjectType.AspNetMvc;

            // Web API 的引用是 System.Web.Http，必须先于 System.Web 判断，否则会被当成 WebForms
            if (Regex.IsMatch(text, @"System\.Web\.Http", RegexOptions.IgnoreCase)) return SourceProjectType.AspNetWebApi;

            if (Regex.IsMatch(text, @"System\.Web\b", RegexOptions.IgnoreCase)) return SourceProjectType.WebForms;

            return SourceProjectType.ClassLibrary;
        }

        private class ComponentRule
        {
            public string Pattern;
            public string Kind;
            public string Decision;   // Replace / Manual / Drop
            public string Target;
            public string Note;
            public string Reason;
        }

        // 判定原则：有成熟开源替代的 → Replace（生成对应代码）；
        // 依赖 Windows 运行时/客户端的 → Manual（写进人工项，附替代思路）；
        // 连替代方案都不成立的 → Drop。
        private static readonly ComponentRule[] Rules =
        {
            new ComponentRule
            {
                Pattern = @"CrystalDecisions|CrystalReportViewer|\.rpt\b|GridppReport|Grid\+\+|FastReport|StiReport|Stimulsoft|Microsoft\.Reporting|ReportViewer|\.rdlc\b",
                Kind = "报表", Decision = "Replace",
                Target = "EasyExcel（Excel）+ OpenPDF（PDF）",
                Note = "报表数据集转成 SqlMapper 查询，版式按字段/分组重排，不再依赖设计器文件",
                Reason = "报表设计器是 Windows 专有的，版式数据无法自动迁移，但输出物可以用开源库重建"
            },
            new ComponentRule
            {
                Pattern = @"System\.Drawing\.Printing|PrintDocument|PrintPreviewDialog|PrintDialog|PageSetupDialog",
                Kind = "打印", Decision = "Replace",
                Target = "浏览器打印页 + 服务端 PDF（OpenPDF）",
                Note = "打印版式按控件坐标重排为 HTML/PDF 模板，走浏览器打印或后端出 PDF 再打",
                Reason = "PrintDocument 直接操作 Windows 打印队列，Web 侧没有对应 API"
            },
            new ComponentRule
            {
                Pattern = @"System\.Windows\.Forms\.DataVisualization|\.MSChart|ChartControl|Series\s*\.Add",
                Kind = "图表", Decision = "Replace",
                Target = "ECharts",
                Note = "按原图表的类型（折线/柱状/饼图）改写为 ECharts option，数据接口沿用现有 API",
                Reason = "WinForms 图表控件是 GDI+ 绘制，前端要换成 Canvas/SVG 图表"
            },
            new ComponentRule
            {
                Pattern = @"Microsoft\.Office\.Interop|Excel\.Application|Word\.Application|Microsoft\.Office\b",
                Kind = "Office 自动化", Decision = "Replace",
                Target = "EasyExcel / Apache POI",
                Note = "服务端不装 Office；导出用 EasyExcel，复杂 Word 模板用 poi-tl",
                Reason = "服务端 COM 自动化依赖本机 Office，Linux 部署直接不可用"
            },
            new ComponentRule
            {
                Pattern = @"SmtpClient|System\.Net\.Mail",
                Kind = "邮件", Decision = "Replace",
                Target = "spring-boot-starter-mail（JavaMailSender）",
                Note = "SmtpClient 的账号/端口搬到 application.yml 的 spring.mail 下",
                Reason = "邮件发送属于标准能力，Java 侧有官方 starter"
            },
            new ComponentRule
            {
                Pattern = @"System\.IO\.Ports|SerialPort",
                Kind = "串口", Decision = "Manual",
                Target = "—",
                Note = "浏览器无法直连串口：保留一个 .NET 边车服务暴露 HTTP，或用 Web Serial（仅 Chrome/Edge）",
                Reason = "串口是操作系统级能力，Java 侧需 jSerialComm 且部署机必须物理连设备"
            },
            new ComponentRule
            {
                Pattern = @"AxInterop|AxHost|SHDocVw|WebBrowser",
                Kind = "ActiveX / 内嵌浏览器", Decision = "Manual",
                Target = "—",
                Note = "ActiveX 只能退役：找厂商的 HTTP 接口，或用 iframe 打开外部系统",
                Reason = "ActiveX 依赖 IE 内核，现代浏览器已不支持"
            },
            new ComponentRule
            {
                Pattern = @"System\.Speech|SpeechSynthesizer|SpeechRecognitionEngine",
                Kind = "语音", Decision = "Manual",
                Target = "云端 TTS / ASR（按需选）",
                Note = "改为调用云端语音服务，前端用 MediaRecorder 录音后上传",
                Reason = "SAPI 是 Windows 本地语音引擎，Web 侧需换云端服务"
            },
            new ComponentRule
            {
                Pattern = @"System\.ServiceProcess|Registry\.LocalMachine|Registry\.CurrentUser|RegistryKey",
                Kind = "Windows 服务 / 注册表", Decision = "Manual",
                Target = "—",
                Note = "配置搬到 application.yml 或配置中心；常驻任务改 systemd / 容器编排",
                Reason = "注册表与服务控制管理器在 Linux 上没有对应物"
            },
            new ComponentRule
            {
                Pattern = @"DllImport\s*\(\s*""(user32|kernel32|winspool|gdi32)",
                Kind = "Win32 P/Invoke", Decision = "Manual",
                Target = "—",
                Note = "窗口/打印/硬件级调用需找 Java 等价库，或把这段能力留在 .NET 边车服务里",
                Reason = "P/Invoke 直接绑定 Windows API，Java 无法等价调用"
            }
        };

        private static void DetectUnsupported(ProjectIr ir, List<string> files)
        {
            foreach (string file in files)
            {
                string text;
                try { text = File.ReadAllText(file); } catch { continue; }

                foreach (ComponentRule rule in Rules)
                {
                    if (!Regex.IsMatch(text, rule.Pattern, RegexOptions.IgnoreCase)) continue;
                    string name = Path.GetFileName(file);
                    if (ir.Unsupported.Any(u => u.Kind == rule.Kind && u.Name == name)) continue;

                    ir.Unsupported.Add(new UnsupportedSpec
                    {
                        Kind = rule.Kind,
                        Name = name,
                        Reason = rule.Reason,
                        Decision = rule.Decision,
                        Target = rule.Target,
                        Note = rule.Note
                    });
                }
            }
        }
    }
}