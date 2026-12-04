using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CsConvert.Generation
{
    /// <summary>
    /// WinForms / WPF 页面 → Vue3 + Element Plus 页面。
    /// 目标不是"看起来像"，而是"能跑"：表单绑定、按钮打接口、表格渲染、打印与导出都落地。
    /// </summary>
    public class VuePageWriter
    {
        private readonly bool _hasReport;

        public VuePageWriter(bool hasReport)
        {
            _hasReport = hasReport;
        }

        public string Build(PageSpecView page)
        {
            var sb = new StringBuilder();

            sb.AppendLine("<template>");
            sb.AppendLine("  <div class=\"page\">");
            sb.AppendLine("    <el-card shadow=\"never\" class=\"card\">");
            sb.AppendLine("      <template #header>");
            sb.AppendLine("        <div class=\"card-head\">");
            sb.AppendLine("          <span class=\"title\">" + page.Title + "</span>");
            sb.AppendLine("          <el-tag size=\"small\" type=\"info\">迁移自 " + page.SourceName + "</el-tag>");
            sb.AppendLine("        </div>");
            sb.AppendLine("      </template>");
            sb.AppendLine();
            sb.AppendLine("      <el-form ref=\"formRef\" :model=\"form\" label-width=\"" + page.LabelWidth + "px\" @submit.prevent>");

            foreach (var f in page.Fields)
            {
                sb.AppendLine("        <el-form-item label=\"" + f.Label + "\">");
                sb.AppendLine("          " + f.Tag);
                sb.AppendLine("        </el-form-item>");
            }

            if (page.Buttons.Count > 0)
            {
                sb.AppendLine("        <el-form-item>");
                foreach (var b in page.Buttons)
                    sb.AppendLine("          <el-button" + b.Style + " :loading=\"loading\" @click=\"" + b.Handler + "\">" + b.Text + "</el-button>");
                sb.AppendLine("        </el-form-item>");
            }

            sb.AppendLine("      </el-form>");
            sb.AppendLine("    </el-card>");

            if (page.HasGrid)
            {
                sb.AppendLine();
                sb.AppendLine("    <el-card shadow=\"never\" class=\"card\">");
                sb.AppendLine("      <template #header>");
                sb.AppendLine("        <div class=\"card-head\">");
                sb.AppendLine("          <span class=\"title\">数据列表</span>");
                sb.AppendLine("          <div class=\"tools\">");
                sb.AppendLine("            <el-button size=\"small\" @click=\"printRows\">打印</el-button>");
                if (_hasReport)
                {
                    sb.AppendLine("            <el-button size=\"small\" @click=\"exportExcel\">导出 Excel</el-button>");
                    sb.AppendLine("            <el-button size=\"small\" @click=\"exportPdf\">导出 PDF</el-button>");
                }
                sb.AppendLine("          </div>");
                sb.AppendLine("        </div>");
                sb.AppendLine("      </template>");
                sb.AppendLine("      <el-table v-loading=\"loading\" :data=\"rows\" border stripe size=\"small\" style=\"width: 100%\">");
                sb.AppendLine("        <el-table-column type=\"index\" label=\"#\" width=\"56\" />");
                sb.AppendLine("        <el-table-column v-for=\"col in columns\" :key=\"col.prop\" :prop=\"col.prop\" :label=\"col.label\" min-width=\"120\" show-overflow-tooltip />");
                sb.AppendLine("        <template #empty><el-empty description=\"暂无数据，先执行查询\" /></template>");
                sb.AppendLine("      </el-table>");
                sb.AppendLine("    </el-card>");
            }

            sb.AppendLine("  </div>");
            sb.AppendLine("</template>");
            sb.AppendLine();
            sb.AppendLine("<script setup>");
            sb.AppendLine("import { reactive, ref, computed } from 'vue'");
            sb.AppendLine("import { ElMessage } from 'element-plus'");
            sb.AppendLine("import request from '../api/http'");
            sb.AppendLine();
            sb.AppendLine("const TITLE = '" + page.Title + "'");
            sb.AppendLine("const loading = ref(false)");
            sb.AppendLine("const formRef = ref(null)");
            sb.AppendLine("const rows = ref([])");
            sb.AppendLine("const form = reactive({");
            foreach (var f in page.Fields)
                sb.AppendLine("  " + f.Field + ": " + f.Initial + ",");
            sb.AppendLine("})");
            sb.AppendLine();

            if (page.HasGrid)
            {
                sb.AppendLine("// 列优先取源 DataGridView 的列定义，取不到就从返回数据的第一条推断");
                sb.AppendLine("const columns = computed(() => {");
                if (page.GridColumns.Count > 0)
                {
                    sb.AppendLine("  const fixed = [");
                    foreach (var c in page.GridColumns)
                        sb.AppendLine("    { prop: '" + c.Prop + "', label: '" + c.Label + "' },");
                    sb.AppendLine("  ]");
                    sb.AppendLine("  return fixed");
                }
                else
                {
                    sb.AppendLine("  return rows.value.length ? Object.keys(rows.value[0]).map(k => ({ prop: k, label: k })) : []");
                }
                sb.AppendLine("})");
                sb.AppendLine();
            }

            foreach (var a in page.Actions)
            {
                sb.AppendLine("async function " + a.Handler + "() {");
                if (a.NoRequest)
                {
                    sb.AppendLine("  ElMessage.info('" + a.Text + "：该操作原为客户端本地行为，未生成后端接口')");
                    sb.AppendLine("}");
                    sb.AppendLine();
                    continue;
                }
                sb.AppendLine("  loading.value = true");
                sb.AppendLine("  try {");
                if (a.HttpMethod == "GET")
                    sb.AppendLine("    const { data } = await request.get('" + a.Route + "')");
                else
                    sb.AppendLine("    const { data } = await request.post('" + a.Route + "', form)");
                sb.AppendLine("    if (data.code !== 0) {");
                sb.AppendLine("      ElMessage.error(data.message || '操作失败')");
                sb.AppendLine("      return");
                sb.AppendLine("    }");
                if (page.HasGrid)
                    sb.AppendLine("    if (Array.isArray(data.data)) rows.value = data.data");
                sb.AppendLine("    ElMessage.success('操作成功')");
                sb.AppendLine("  } catch (e) {");
                sb.AppendLine("    ElMessage.error('请求失败：' + (e.message || e))");
                sb.AppendLine("  } finally {");
                sb.AppendLine("    loading.value = false");
                sb.AppendLine("  }");
                sb.AppendLine("}");
                sb.AppendLine();
            }

            if (page.HasGrid)
            {
                sb.AppendLine("function printRows() {");
                sb.AppendLine("  const cols = columns.value");
                sb.AppendLine("  const head = cols.map(c => '<th>' + c.label + '</th>').join('')");
                sb.AppendLine("  const body = rows.value.map(r => '<tr>' + cols.map(c => '<td>' + (r[c.prop] ?? '') + '</td>').join('') + '</tr>').join('')");
                sb.AppendLine("  const win = window.open('', '_blank')");
                sb.AppendLine("  if (!win) {");
                sb.AppendLine("    ElMessage.warning('浏览器拦截了打印窗口，请允许弹出窗口')");
                sb.AppendLine("    return");
                sb.AppendLine("  }");
                sb.AppendLine("  win.document.write('<html><head><title>' + TITLE + '</title><style>'");
                sb.AppendLine("    + 'body{font-family:\\'Microsoft YaHei\\',sans-serif;padding:16px;color:#222}'");
                sb.AppendLine("    + 'h3{margin:0 0 12px;font-size:16px}'");
                sb.AppendLine("    + 'table{width:100%;border-collapse:collapse;font-size:12px}'");
                sb.AppendLine("    + 'th,td{border:1px solid #888;padding:6px 8px;text-align:left}'");
                sb.AppendLine("    + 'thead{background:#f2f2f2}'");
                sb.AppendLine("    + '@media print{@page{margin:12mm}body{padding:0}}'");
                sb.AppendLine("    + '</style></head><body><h3>' + TITLE + '</h3><table><thead><tr>' + head + '</tr></thead><tbody>' + body + '</tbody></table></body></html>')");
                sb.AppendLine("  win.document.close()");
                sb.AppendLine("  win.focus()");
                sb.AppendLine("  win.print()");
                sb.AppendLine("}");
                sb.AppendLine();
            }

            if (_hasReport && page.HasGrid)
            {
                sb.AppendLine("function payload() {");
                sb.AppendLine("  return { title: TITLE, columns: columns.value.map(c => c.label), rows: rows.value }");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine("async function exportExcel() {");
                sb.AppendLine("  const res = await request.post('/api/export/excel', payload(), { responseType: 'blob' })");
                sb.AppendLine("  download(res.data, TITLE + '.xlsx')");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine("async function exportPdf() {");
                sb.AppendLine("  const res = await request.post('/api/export/pdf', payload(), { responseType: 'blob' })");
                sb.AppendLine("  download(res.data, TITLE + '.pdf')");
                sb.AppendLine("}");
                sb.AppendLine();
                sb.AppendLine("function download(blob, filename) {");
                sb.AppendLine("  const url = URL.createObjectURL(new Blob([blob]))");
                sb.AppendLine("  const a = document.createElement('a')");
                sb.AppendLine("  a.href = url");
                sb.AppendLine("  a.download = filename");
                sb.AppendLine("  a.click()");
                sb.AppendLine("  URL.revokeObjectURL(url)");
                sb.AppendLine("}");
                sb.AppendLine();
            }

            sb.AppendLine("</script>");
            sb.AppendLine();
            sb.AppendLine("<style scoped>");
            sb.AppendLine(".page { padding: 4px; }");
            sb.AppendLine(".card { margin-bottom: 12px; border-radius: 6px; }");
            sb.AppendLine(".card-head { display: flex; align-items: center; justify-content: space-between; }");
            sb.AppendLine(".card-head .title { font-size: 15px; font-weight: 600; color: #1f2329; }");
            sb.AppendLine(".tools { display: flex; gap: 8px; }");
            sb.AppendLine("</style>");

            return sb.ToString();
        }
    }

    public class VueField
    {
        public string Label { get; set; }
        public string Field { get; set; }
        public string Tag { get; set; }
        public string Initial { get; set; }
    }

    public class VueButton
    {
        public string Text { get; set; }
        public string Handler { get; set; }
        public string Style { get; set; }
    }

    public class VueColumn
    {
        public string Prop { get; set; }
        public string Label { get; set; }
    }

    public class VueAction
    {
        public string Handler { get; set; }
        public string Route { get; set; }
        public string HttpMethod { get; set; }
        public string Text { get; set; }
        public bool NoRequest { get; set; }
    }

    public class PageSpecView
    {
        public string Title { get; set; }
        public string SourceName { get; set; }
        public int LabelWidth { get; set; } = 110;
        public List<VueField> Fields { get; set; } = new List<VueField>();
        public List<VueButton> Buttons { get; set; } = new List<VueButton>();
        public List<VueAction> Actions { get; set; } = new List<VueAction>();
        public List<VueColumn> GridColumns { get; set; } = new List<VueColumn>();
        public bool HasGrid { get; set; }
    }
}