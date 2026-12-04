using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using CsConvert.Ai;
using CsConvert.Analysis;
using CsConvert.Generation;
using CsConvert.Ir;
using CsConvert.Verify;

namespace CsConvert.Cli
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Length == 0 || args[0] == "help" || args[0] == "--help" || args[0] == "-h")
            {
                PrintHelp();
                return 0;
            }

            try
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "scan": return Scan(args);
                    case "gen": return Gen(args);
                    case "translate": return Translate(args).GetAwaiter().GetResult();
                    case "repair": return Repair(args).GetAwaiter().GetResult();
                    case "verify": return VerifyCmd(args);
                    case "ai": return AiCmd(args);
                    default:
                        Console.WriteLine("未知命令：" + args[0]);
                        PrintHelp();
                        return 1;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("失败：" + ex.Message);
                return 2;
            }
        }

        // ---------- scan ----------

        private static int Scan(string[] args)
        {
            string path = Args.Positional(args, 1) ?? ".";
            ProjectIr ir = new ProjectLoader().Load(path);

            string outFile = Args.Option(args, "--out")
                ?? Path.Combine(Directory.GetCurrentDirectory(), "project-ir.json");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
            File.WriteAllText(outFile, JsonSerializer.Serialize(ir, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), new UTF8Encoding(false));

            Console.WriteLine("源工程：" + ir.ProjectName + "（" + ir.Type + "）");
            Console.WriteLine("页面/窗体：" + ir.Pages.Count + "，事件：" + ir.Pages.Sum(p => p.Actions.Count)
                + "，接口：" + ir.Apis.Count + "，内联 SQL：" + ir.Sqls.Count);
            Console.WriteLine("服务类：" + ir.Services.Count + "，模型类：" + ir.Models.Count
                + "，无法自动转换：" + ir.Unsupported.Count);
            Console.WriteLine("IR 已写入：" + Path.GetFullPath(outFile));

            foreach (PageSpec p in ir.Pages)
                Console.WriteLine("  [页面] " + p.Name + "  " + p.Title + "  控件 " + Count(p) + "  事件 " + p.Actions.Count);

            foreach (UnsupportedSpec u in ir.Unsupported)
                Console.WriteLine("  [" + (u.Decision == "Replace" ? "已替换" : "人工") + "] " + u.Kind + " -> " + u.Name
                    + (string.IsNullOrWhiteSpace(u.Target) || u.Target == "—" ? string.Empty : "（" + u.Target + "）"));

            return 0;
        }

        // ---------- gen ----------

        private static int Gen(string[] args)
        {
            string path = Args.Positional(args, 1) ?? ".";
            string outDir = Args.Option(args, "--out") ?? Path.Combine(path, "output-java");
            string stackKey = Args.Option(args, "--stack") ?? "java8";
            string pkg = Args.Option(args, "--package") ?? "com.example.migrated";

            ProjectIr ir = new ProjectLoader().Load(path);
            if (ir.Pages.Count == 0 && ir.Apis.Count == 0)
            {
                Console.WriteLine("没有找到可转换的页面或接口。确认路径下是 WinForms / WPF / ASP.NET 工程。");
                return 1;
            }

            StackProfile stack = StackProfile.Resolve(stackKey);
            GenerationResult gen = new SpringBootGenerator().Generate(ir, stack, outDir, pkg);

            string report = new ReportWriter().Write(ir, gen, Path.Combine(outDir, "reports"));

            Console.WriteLine("目标栈：" + stack.Name);
            Console.WriteLine("生成 " + gen.Files.Count + " 个文件 -> " + gen.OutDir);
            foreach (string w in gen.Warnings) Console.WriteLine("提示：" + w);
            Console.WriteLine("待翻译方法：" + (ir.Pages.Sum(p => p.Actions.Count) + ir.Apis.Count
                + ir.Services.Sum(s => s.Methods.Count)));
            Console.WriteLine("报告：" + report);
            return 0;
        }

        // ---------- translate ----------

        private static async System.Threading.Tasks.Task<int> Translate(string[] args)
        {
            string outDir = Args.Option(args, "--out") ?? ".";
            string only = Args.Option(args, "--only");
            AiSettings settings = AiSettings.Load();

            string provider = Args.Option(args, "--provider");
            if (!string.IsNullOrWhiteSpace(provider))
            {
                settings.Provider = provider;
                if (AiSettings.Presets.TryGetValue(provider, out string preset) && !string.IsNullOrWhiteSpace(preset))
                    settings.BaseUrl = preset;
            }
            settings.BaseUrl = Args.Option(args, "--url") ?? settings.BaseUrl;
            settings.Model = Args.Option(args, "--model") ?? settings.Model;
            settings.ApiKey = Args.Option(args, "--key") ?? settings.ApiKey;

            Console.WriteLine("模型：" + settings.Provider + " / " + settings.Model + " @ " + settings.NormalizedBaseUrl());
            Console.WriteLine("Key：" + settings.MaskedKey());

            var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("已请求停止..."); };

            var translator = new CodeTranslator
            {
                Force = args.Any(a => string.Equals(a, "--force", StringComparison.OrdinalIgnoreCase))
            };

            TranslateReport report = await translator
                .RunAsync(outDir, settings, Args.Option(args, "--stack") ?? "Spring Boot", only, cts.Token);

            string log = Path.Combine(outDir, "reports",
                "ai_translate_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".md");
            Directory.CreateDirectory(Path.GetDirectoryName(log));
            File.WriteAllText(log,
                "# AI 翻译记录\n\n- 总数：" + report.Total + "\n- 规则转译：" + report.RuleTranslated
                + "\n- SQL 规则：" + report.SqlTranslated + "\n- 事件转前端：" + report.UiMoved + "\n- 模型翻译：" + report.Translated + "\n- 已翻过跳过：" + report.Skipped
                + "\n- 失败：" + report.Failed + "\n\n```\n" + string.Join("\n", report.Details) + "\n```\n",
                new UTF8Encoding(false));

            Console.WriteLine("完成：规则 " + report.RuleTranslated + " / SQL " + report.SqlTranslated + " / 前端 " + report.UiMoved
                + " / 模型 " + report.Translated + " / 跳过 " + report.Skipped
                + " / 失败 " + report.Failed + " / 共 " + report.Total);
            Console.WriteLine("记录：" + log);

            // 自动翻译率：规则 + 模型 / 需要翻译的总数
            int done = report.RuleTranslated + report.SqlTranslated + report.UiMoved + report.Translated;
            if (report.Total > 0)
                Console.WriteLine("自动翻译率：" + (done * 100 / report.Total) + "%（"
                    + done + "/" + report.Total + "），其中 " + (report.RuleTranslated + report.SqlTranslated + report.UiMoved) + " 个未花 token");

            // 翻译完立刻编译一遍：这是"AI 产物必须可编译"的第一道闸
            if (File.Exists(Path.Combine(outDir, "pom.xml")))
            {
                VerifyResult vr = new JavaVerifier().Verify(outDir, 240);
                if (vr.Ran)
                {
                    Console.WriteLine(vr.Success ? "编译校验：通过" : "编译校验：失败（错误已写入 reports\\compile_errors.txt）");
                    if (!vr.Success)
                        File.WriteAllText(Path.Combine(outDir, "reports", "compile_errors.txt"), vr.Output, new UTF8Encoding(false));
                }
            }

            // 编译不过就自动喂回模型修，默认两轮；--fix 0 可关闭
            int fixRounds = int.TryParse(Args.Option(args, "--fix"), out int f) ? f : 2;
            if (fixRounds > 0)
            {
                FixReport fix = await new CompileFixer().RunAsync(outDir, settings, fixRounds, cts.Token);
                Console.WriteLine("编译自愈：" + (fix.Compiled ? "通过" : "仍未通过")
                    + "，轮次 " + fix.Rounds + "，重写文件 " + fix.FilesFixed);
                foreach (string d in fix.Details) Console.WriteLine("  " + d);
            }

            return report.Failed > 0 ? 1 : 0;
        }

        // ---------- repair ----------

        private static async System.Threading.Tasks.Task<int> Repair(string[] args)
        {
            string outDir = Args.Option(args, "--out") ?? ".";
            int rounds = int.TryParse(Args.Option(args, "--rounds"), out int r) ? r : 3;
            AiSettings settings = AiSettings.Load();

            string provider = Args.Option(args, "--provider");
            if (!string.IsNullOrWhiteSpace(provider))
            {
                settings.Provider = provider;
                if (AiSettings.Presets.TryGetValue(provider, out string preset) && !string.IsNullOrWhiteSpace(preset))
                    settings.BaseUrl = preset;
            }
            settings.BaseUrl = Args.Option(args, "--url") ?? settings.BaseUrl;
            settings.Model = Args.Option(args, "--model") ?? settings.Model;
            settings.ApiKey = Args.Option(args, "--key") ?? settings.ApiKey;

            Console.WriteLine("模型：" + settings.Provider + " / " + settings.Model + " @ " + settings.NormalizedBaseUrl());
            Console.WriteLine("自愈轮次上限：" + rounds);

            FixReport fix = await new CompileFixer().RunAsync(outDir, settings, rounds, CancellationToken.None);
            Console.WriteLine("结果：" + (fix.Compiled ? "编译通过" : "仍未通过") + "，轮次 " + fix.Rounds
                + "，重写文件 " + fix.FilesFixed);
            foreach (string d in fix.Details) Console.WriteLine("  " + d);

            return fix.Compiled ? 0 : 1;
        }

        // ---------- verify ----------

        private static int VerifyCmd(string[] args)
        {
            string outDir = Args.Option(args, "--out") ?? ".";
            int timeout = int.TryParse(Args.Option(args, "--timeout"), out int t) ? t : 300;

            VerifyResult r = new JavaVerifier().Verify(outDir, timeout);
            if (!r.Ran)
            {
                Console.WriteLine(r.Output);
                return 0;
            }

            Console.WriteLine((r.Success ? "编译通过" : "编译失败") + "（exit " + r.ExitCode + "）");
            Console.WriteLine(r.Output);
            return r.Success ? 0 : 1;
        }

        // ---------- ai ----------

        private static int AiCmd(string[] args)
        {
            string sub = Args.Positional(args, 1) ?? "test";

            if (sub == "init")
            {
                AiSettings settings = AiSettings.Load();
                settings.Provider = Args.Option(args, "--provider") ?? settings.Provider;
                if (AiSettings.Presets.TryGetValue(settings.Provider, out string preset) && !string.IsNullOrWhiteSpace(preset))
                    settings.BaseUrl = Args.Option(args, "--url") ?? preset;
                settings.BaseUrl = Args.Option(args, "--url") ?? settings.BaseUrl;
                settings.Model = Args.Option(args, "--model") ?? settings.Model;
                settings.ApiKey = Args.Option(args, "--key") ?? settings.ApiKey;
                settings.Save();
                Console.WriteLine("配置已写入：" + AiSettings.ConfigPath);
                Console.WriteLine("  provider = " + settings.Provider);
                Console.WriteLine("  baseUrl  = " + settings.NormalizedBaseUrl());
                Console.WriteLine("  model    = " + settings.Model);
                Console.WriteLine("  apiKey   = " + settings.MaskedKey());
                Console.WriteLine("提示：Key 已用 Windows DPAPI（当前用户）加密后写入配置文件，换账户或换机器需重新填写");
                return 0;
            }

            AiSettings cfg = AiSettings.Load();
            cfg.Provider = Args.Option(args, "--provider") ?? cfg.Provider;
            cfg.BaseUrl = Args.Option(args, "--url") ?? cfg.BaseUrl;
            cfg.Model = Args.Option(args, "--model") ?? cfg.Model;
            cfg.ApiKey = Args.Option(args, "--key") ?? cfg.ApiKey;

            using (var client = new AiClient(cfg))
            {
                if (sub == "models")
                {
                    List<string> models = client.ListModelsAsync(CancellationToken.None).GetAwaiter().GetResult();
                    Console.WriteLine("可用模型（" + models.Count + "）：");
                    foreach (string m in models) Console.WriteLine("  " + m);
                    return 0;
                }

                Console.WriteLine("测试 " + client.Endpoint + " ...");
                string reply = client.ChatAsync(new List<ChatMessage>
                {
                    new ChatMessage("system", "你是一个连通性测试助手。"),
                    new ChatMessage("user", "只回复两个字：连通")
                }, CancellationToken.None).GetAwaiter().GetResult();

                Console.WriteLine("返回：" + reply.Trim());
                Console.WriteLine("OK");
                return 0;
            }
        }

        // ---------- helpers ----------

        private static int Count(PageSpec page) => page.Controls.Sum(c => 1 + CountNode(c));

        private static int CountNode(ControlNode node) => node.Children.Sum(c => 1 + CountNode(c));

        private static void PrintHelp()
        {
            Console.WriteLine(@"CsConvert — .NET 遗留代码转 Spring Boot

用法:
  csconvert scan <工程路径> [--out project-ir.json]
      只读分析：识别 WinForms / WPF / ASP.NET，输出统一 IR 和统计

  csconvert gen <工程路径> --out <输出目录> [--stack java8|java17] [--package com.example.demo]
      生成 Spring Boot 工程骨架 + Vue 页面 + Mapper + 迁移报告
      业务方法体保留 @AI-BEGIN 标记，等待 translate 回填

  csconvert translate --out <输出目录> [--only LoginForm] [--provider ollama|ark|deepseek]
                      [--url ...] [--model ...] [--key ...] [--force] [--fix 2]
      逐方法翻译：先规则转译（不花 token），拿不准的才调模型；
      翻完自动编译，编译失败默认再喂回模型自愈 2 轮（--fix 0 关闭）

  csconvert repair --out <输出目录> [--rounds 3]
      只跑编译自愈：报错 → 模型改 → 再编译，直到通过或轮次用完

  csconvert verify --out <输出目录> [--timeout 300]
      mvn compile 编译校验

  csconvert ai init|test|models
      AI 配置与连通性检查

环境变量: CSCONVERT_AI_PROVIDER / CSCONVERT_AI_URL / CSCONVERT_AI_MODEL / CSCONVERT_AI_KEY
");
        }
    }

    internal static class Args
    {
        public static string Positional(string[] args, int index)
        {
            var list = new List<string>();
            for (int i = 1; i < args.Length; i++)
                if (!args[i].StartsWith("--", StringComparison.Ordinal)) list.Add(args[i]);
            return index - 1 < list.Count ? list[index - 1] : null;
        }

        public static string Option(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }
    }
}