using System;
using System.IO;
using System.Linq;
using System.Text;
using CsConvert.Ir;

namespace CsConvert.Generation
{
    /// <summary>迁移报告：告诉人哪些能自动、哪些要人工，以及待翻译清单。</summary>
    public class ReportWriter
    {
        public string Write(ProjectIr ir, GenerationResult gen, string reportDir)
        {
            Directory.CreateDirectory(reportDir);
            string path = Path.Combine(reportDir,
                "report_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".md");

            var sb = new StringBuilder();
            sb.AppendLine("# .NET → Java 迁移报告");
            sb.AppendLine();
            sb.AppendLine("- 源工程：" + ir.ProjectName + "（" + ir.Type + "）");
            sb.AppendLine("- 源路径：" + ir.RootPath);
            sb.AppendLine("- 目标栈：" + gen.Stack.Name);
            sb.AppendLine("- 生成目录：" + gen.OutDir);
            sb.AppendLine("- 生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine();

            int todo = ir.Pages.Sum(p => p.Actions.Count) + ir.Apis.Count;
            sb.AppendLine("## 总览");
            sb.AppendLine();
            sb.AppendLine("| 指标 | 数量 |");
            sb.AppendLine("|---|---|");
            sb.AppendLine("| 页面 / 窗体 | " + ir.Pages.Count + " |");
            sb.AppendLine("| 用户操作（事件） | " + ir.Pages.Sum(p => p.Actions.Count) + " |");
            sb.AppendLine("| HTTP 接口（原 Controller） | " + ir.Apis.Count + " |");
            int replace = ir.Unsupported.Count(u => u.Decision == "Replace");
            int manual = ir.Unsupported.Count(u => u.Decision != "Replace");

            sb.AppendLine("| 内联 SQL | " + ir.Sqls.Count + " |");
            sb.AppendLine("| SQL 已自动转换（T-SQL → MySQL） | " + ir.Sqls.Count(s => s.Converted) + " |");
            sb.AppendLine("| 能力项：已用开源替代 | " + replace + " |");
            sb.AppendLine("| 能力项：需人工重写 | " + manual + " |");
            sb.AppendLine("| 待 AI 翻译的方法 | " + todo + " |");
            sb.AppendLine("| 生成文件 | " + gen.Files.Count + " |");
            sb.AppendLine();

            if (ir.Pages.Count > 0)
            {
                sb.AppendLine("## 页面");
                sb.AppendLine();
                sb.AppendLine("| 源窗体 | 路由 | 控件数 | 事件数 | 生成的前端页面 |");
                sb.AppendLine("|---|---|---|---|---|");
                foreach (PageSpec p in ir.Pages)
                {
                    sb.AppendLine("| " + p.Name + " | " + "/" + CsConvert.Analysis.Naming.Kebab(p.Name) + " | " + Count(p) + " | " + p.Actions.Count + " | " + p.Name + ".vue |");
                }
                sb.AppendLine();
            }

            if (ir.Apis.Count > 0)
            {
                sb.AppendLine("## 接口");
                sb.AppendLine();
                sb.AppendLine("| 原 Controller | 方法 | 目标路由 |");
                sb.AppendLine("|---|---|---|");
                foreach (ApiSpec a in ir.Apis)
                    sb.AppendLine("| " + a.Controller + " | " + a.Method + " | " + a.HttpMethod + " " + a.Route + " |");
                sb.AppendLine();
            }

            if (ir.Sqls.Count > 0)
            {
                sb.AppendLine("## SQL 方言转换");
                sb.AppendLine();
                sb.AppendLine("已按 T-SQL → MySQL 8 自动改写，生成在 `mapper/MigratedSqlMapper.java`，可直接对照原句复核。");
                sb.AppendLine();
                sb.AppendLine("| # | 出处 | 表 | 参数 | 需人工确认 |");
                sb.AppendLine("|---|---|---|---|---|");
                int i = 0;
                foreach (SqlSpec s in ir.Sqls)
                {
                    i++;
                    sb.AppendLine("| " + i + " | " + s.Owner + " | " + string.Join(", ", s.Tables)
                        + " | " + (s.Parameters.Count == 0 ? "—" : string.Join(", ", s.Parameters))
                        + " | " + (s.Warnings.Count == 0 ? "无" : string.Join("；", s.Warnings)) + " |");
                }
                sb.AppendLine();
            }

            if (ir.Unsupported.Count > 0)
            {
                sb.AppendLine("## 专有能力项：能替换的已替换");
                sb.AppendLine();
                sb.AppendLine("| 类型 | 位置 | 处理 | 替代方案 | 注意 |");
                sb.AppendLine("|---|---|---|---|---|");
                foreach (UnsupportedSpec u in ir.Unsupported)
                {
                    string decision = u.Decision == "Replace" ? "已生成替代代码" : (u.Decision == "Drop" ? "建议下线" : "人工重写");
                    sb.AppendLine("| " + u.Kind + " | " + u.Name + " | " + decision + " | " + (u.Target ?? "—") + " | " + (u.Note ?? u.Reason) + " |");
                }
                sb.AppendLine();

                var manualItems = ir.Unsupported.Where(u => u.Decision != "Replace").ToList();
                if (manualItems.Count > 0)
                {
                    sb.AppendLine("### 只能人工处理的部分");
                    sb.AppendLine();
                    foreach (UnsupportedSpec u in manualItems)
                        sb.AppendLine("- **" + u.Kind + "**（" + u.Name + "）：" + u.Reason + " 建议：" + (u.Note ?? "重写方案"));
                    sb.AppendLine();
                }

                if (ir.Unsupported.Any(u => u.Decision == "Replace"))
                {
                    sb.AppendLine("### 已生成的替代代码");
                    sb.AppendLine();
                    sb.AppendLine("- `dto/ExportRequest.java`：导出载荷（标题 + 列 + 数据行）");
                    sb.AppendLine("- `service/ExportService.java`：EasyExcel 写 xlsx、OpenPDF 写 pdf");
                    sb.AppendLine("- `controller/ExportController.java`：`POST /api/export/excel`、`POST /api/export/pdf`");
                    sb.AppendLine("- 页面上的「打印」「导出 Excel」「导出 PDF」按钮已接好；打印走浏览器打印，样式在弹窗内联");
                    sb.AppendLine();
                }
            }

            sb.AppendLine("## 下一步");
            sb.AppendLine();
            sb.AppendLine("1. `csconvert translate --out <生成目录>` 让模型填业务方法体");
            sb.AppendLine("2. `csconvert verify --out <生成目录>` 编译校验");
            sb.AppendLine("3. 逐条复核 `MigratedSqlMapper` 里带 TODO 的 SQL，改连接串与库名");
            sb.AppendLine("4. 报表版式按原设计稿在 `ExportService` / 页面里重排（数据已通，只剩版式）");
            sb.AppendLine("5. 上表「只能人工处理」的项按建议改：串口找边车服务、ActiveX 找厂商 API");
            sb.AppendLine();

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }

        private static int Count(PageSpec page)
        {
            int n = 0;
            foreach (ControlNode c in page.Controls) n += 1 + CountNode(c);
            return n;
        }

        private static int CountNode(ControlNode node)
        {
            int n = 0;
            foreach (ControlNode c in node.Children) n += 1 + CountNode(c);
            return n;
        }
    }
}