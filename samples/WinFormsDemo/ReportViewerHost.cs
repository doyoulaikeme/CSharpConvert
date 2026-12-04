using System;

namespace WinFormsDemo
{
    /// <summary>
    /// 遗留的报表宿主：用 RDLC / Crystal 设计器做的"锁定账号统计表"。
    /// 这块默认不参与编译（本机没装报表组件），CsConvert 只做静态识别，
    /// 迁移时替换成 ExportService（EasyExcel / OpenPDF）。
    /// </summary>
    public class ReportViewerHost
    {
#if REPORTING
        private Microsoft.Reporting.WinForms.ReportViewer _viewer;
        private CrystalDecisions.CrystalReports.Engine.ReportDocument _report;

        public void Show()
        {
            _report = new CrystalDecisions.CrystalReports.Engine.ReportDocument();
            _report.Load(@"Reports\LockedAccounts.rpt");
            _viewer.LocalReport.ReportPath = @"Reports\LockedAccounts.rdlc";
            _viewer.RefreshReport();
        }
#endif

        public string Description
        {
            get { return "锁定账号统计表（原 Crystal Reports .rpt + RDLC 双份）"; }
        }
    }
}