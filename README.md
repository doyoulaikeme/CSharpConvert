# CSharpConvert — .NET 遗留代码转 Java / Spring Boot 的 AI 重构助手

把 WinForms、WPF、ASP.NET（Web API / MVC）工程先"读成"一份中间表示（IR），再用模板生成 Spring Boot + Vue3 骨架，最后把业务方法体交给大模型逐方法翻译，最后用 Maven 编译做校验回路。

- 运行框架：**.NET Framework 4.8**（与 DBConvertDB 一致，C# 7.3）
- 两个入口：**WPF 图形界面**（`CsConvertGui.exe`）和 **命令行**（`csconvert.exe`），共用同一套 Core
- 目标栈：Spring Boot 2.7.18 + Java 8（默认 `java8`）、Spring Boot 3.2.5 + Java 17（`java17`），持久层 MyBatis-Plus，前端 Vue3 + Element Plus
- 本机验证环境：.NET SDK 5.0.416 构建、Maven 3.6.3、JDK 1.8.0_192

---

## 下载与安装（给使用者）

| 形态 | 文件 | 体积 | 适用 |
|---|---|---|---|
| 常规安装包 | `CSharpConvert-Setup-1.0.0.exe` | 6.56 MB | 已有 .NET 4.8；装到 `Program Files`，带开始菜单、桌面快捷方式、卸载项 |
| 内置运行时安装包 | `CSharpConvert-Setup-1.0.0-with-dotnet48.exe` | 122.16 MB | Win7 SP1、内网无外网、不确定有没有 4.8 的机器 |
| 便携版 | `CSharpConvert-win-x64-v1.0.zip` | 7.78 MB | 解压双击 `启动.bat`，不写注册表 |

下载地址集中在 [Releases · v1.0.0](https://github.com/doyoulaikeme/CSharpConvert/releases/tag/v1.0.0)，SHA-256 见 `docs/SHA256SUMS.txt`（或 Release 里的同名文件）。

1. 运行安装包（或解压便携版后双击 `启动.bat`）。
2. 安装前会显示一页**风险须知**：源码外发、输出覆盖、编译通过≠正确、环境依赖、免责。
3. 装完按界面顺序 ① 扫描 → ② 生成 → ③ 翻译 → ④ 校验 走一遍，`samples\ServiceDemo` 可以在不接模型的情况下跑出 100% 自动翻译率并编译通过。

包内文档：`使用说明.html`（界面与选项、CLI、产物结构、AI 配置、常见问题）、`风险提示.html`（风险清单）、`快速上手.txt`。版本与 SHA-256 见 [docs/RELEASE_NOTES_v1.0.0.md](docs/RELEASE_NOTES_v1.0.0.md)。

安装包由 Inno Setup 6 构建，脚本见 [installer/CSharpConvert.iss](installer/CSharpConvert.iss)；发布目录用 `publish.ps1` 生成。

应用图标：`assets/app.ico` 由 [tools/make-icon.ps1](tools/make-icon.ps1) 生成，视觉是 `C → J`（C 白色、J 琥珀色、中间白色箭头）叠在深蓝→亮蓝渐变的圆角方块上。16 / 24 用放大字母去掉箭头保证像素清晰，32 以上加箭头，共 7 个尺寸；已嵌入两个 exe、WPF 窗口标题栏、任务栏与安装包。改图标后重跑：

```powershell
pwsh -File tools\make-icon.ps1 -Out assets\app.ico
.\publish.ps1                # 重新发布后图标才会进 exe
```

---

## 一、它做什么，不做什么

**做**：业务逻辑层的逐方法翻译 + 编译闭环；UI 层不做"翻译"，做"控件树 → 页面规格 → 模板生成"。

**不做**：整项目一次性机器翻译。理由是没人愿意接手一份"能跑但没人看得懂"的 Java 代码；而且 C# 与 Java 的语法近似会掩盖语义差异（属性事件、`async/await`、LINQ、EF 变更跟踪）。

三种源工程的支持度，实测结论：

| 源工程 | 适配器 | 难度 | 实际表现 |
|---|---|---|---|
| ASP.NET Web API | `AspNetAnalyzer` | 最易 | Controller → `@RestController` 基本 1:1，路由/动词/入参可直接映射 |
| WPF | `WpfAnalyzer` | 中 | MVVM 天然分层，`Binding`/`Command` 直接对应 Vue 的 `v-model`/方法 |
| WinForms | `WinFormsAnalyzer` | 最难 | 逻辑与 UI 事件混写，需要先"逻辑下沉"到 Service 再迁移 |
| WebForms | — | 不建议 | PostBack / ViewState 在 Java 侧无对应物，重写比迁移便宜 |

---

## 二、架构

```
源工程 (.sln / .csproj / *.cs / *.xaml)
   │
   ├─ Analysis/ProjectLoader   类型探测（WinForms / WPF / Web / 类库）+ 专有能力项决策（替换 / 人工）
   ├─ Analysis/*Analyzer       源适配器 → SourceProjectType 对应的分析器
   ├─ Analysis/CodeIndex       Roslyn 语法级索引（类 / 方法 / 属性 / 特性 / 参数）
   ├─ Analysis/SqlExtractor    Roslyn 字面量抽取内联 SQL（沿 + 拼接链求值）
   ├─ Migration/SqlDialect     T-SQL → MySQL 自动改写（字面量打码，避免误伤字符串）
   ▼
ProjectIr（统一中间表示：Pages / Apis / Services / Models / Sqls / Unsupported）
   │
   ├─ Generation/SpringBootGenerator   pom、Application、Result、yml、DTO、Service、Controller、Mapper、导出接口
   ├─ Generation/VuePageWriter         控件树 → Vue3 + Element Plus 页面（表格列、按钮、打印、导出）
   ├─ Generation/ReportWriter          迁移评估报告（先看报告，再决定迁不迁）
   ▼
Java 工程骨架（Service 方法体留 // @AI-BEGIN 标记）
   │
   ├─ Ai/CodeTranslator   逐方法调模型，只替换标记之间的内容
   ├─ Ai/AiClient         Ollama /api/chat 与 OpenAI /chat/completions 两套协议
   ▼
Verify/JavaVerifier → mvn compile，失败就把错误写进 reports/compile_errors.txt
```

设计上的一个关键取舍：**确定性的事不交给模型**。实体、DTO、CRUD、配置、页面骨架全部用模板生成，可复现、可 diff；模型只碰需要语义理解的业务方法和复杂 SQL。模板与 AI 通过标记解耦，重跑幂等：

```java
public Object login(LoginFormRequest req) {
    // @AI-BEGIN login
    // 原始 C#: btnLogin_Click（btnLogin.Click）
    // private void btnLogin_Click(...) { ... }   ← 整段原文以注释保留，供模型阅读
    // @AI-END login
}
```

---

## 三、构建与命令

```powershell
cd D:\C#ConvertJava
dotnet build CSharpConvert.sln -c Debug
```

产物：

- 图形界面：`src\CsConvert.Gui\bin\Debug\net48\CsConvertGui.exe`
- 命令行：`src\CsConvert.Cli\bin\Debug\net48\csconvert.exe`

### 图形界面（推荐）

双击 `CsConvertGui.exe`。界面按三段式组织：左侧三张卡片填参数（① 源工程 ② 输出与目标栈 ③ AI 模型），右侧一条操作栏 + 深色日志面板，底部状态栏显示当前状态和进度，右上角轻提示（Toast）报告结果。

几处和普通 WPF 工具不一样的地方：

- **自绘标题栏**：`WindowChrome` 定制标题栏，拖拽/双击最大化/边缘缩放全部保留；最大化时用 `WM_GETMINMAXINFO` 按显示器工作区修正尺寸，否则无边框窗口会盖住任务栏。
- **统一主题**：`Theme.xaml` 里一套色板与控件样式（圆角输入框、悬停/聚焦态、主按钮、轻量文字按钮、卡片阴影），不用系统默认的灰方块控件。
- **自绘提示框**：`Ui/MessageDialog` 替代 `MessageBox`，圆角卡片 + 按类型变色的图标（信息/成功/警告/错误/询问），确认类带"取消"。安全校验失败、找不到 pom、目录不存在这类硬错误走它。
- **Toast 轻提示**：保存配置、扫描完成、生成 N 个文件、编译通过这类结果用右下角浮层，3 秒自动淡出，不打断操作。
- **日志面板**：深色圆角卡片，行高固定 18px（`RichTextBox` + `LineStackingStrategy=BlockLineHeight`；`TextBox` 行高不可调，中文会被切底），支持选中复制，右上角有「清空 / 复制」。

执行顺序是 ① 扫描分析 → ② 生成骨架 → ③ AI 翻译 → ④ 编译校验。设计上四条铁律不变：扫描只读不动源工程；产物可随时删掉重来；翻译只回填 `@AI-BEGIN` 标记之间；翻译结束自动编译，编译不过会把错误写进 `reports/compile_errors.txt` 并提示。

### 命令行

```powershell
# 1. 只读扫描，产出 IR 和迁移报告（不改任何东西，第一步就该跑这个）
csconvert.exe scan samples\WinFormsDemo --out out\project-ir.json

# 2. 生成 Spring Boot 骨架
csconvert.exe gen samples\WinFormsDemo --out out\java-demo --stack java8 --package com.example.his

# 3. 逐方法 AI 翻译（翻译完自动跑一次 mvn compile）
csconvert.exe translate --out out\java-demo --provider ark --key 你的key --model doubao-seed-1-6-250615

# 4. 单独复验编译
csconvert.exe verify --out out\java-demo --timeout 240

# 5. AI 配置管理
csconvert.exe ai init | test | models
```

`gen` 参数：`--stack java8|java17`、`--package 包名`。`translate` 参数：`--only 方法名` 可只翻一个方法，`--provider/--url/--model/--key` 可临时覆盖配置。

---

## 四、AI 配置

配置文件：`%APPDATA%\CsConvertJava\ai.json`（首次运行 `ai init` 生成）。默认指向本地 Ollama：`http://127.0.0.1:11434`，模型 `qwen2.5-coder:14b`。

内置预设地址：`ollama` / `lmstudio` / `vllm` / `ark`（豆包方舟 `https://ark.cn-beijing.volces.com/api/v3`）/ `deepseek` / `siliconflow` / `dashscope` / `zhipu` / `openai` / `custom`。也可以用环境变量盖：`CSCONVERT_AI_PROVIDER`、`CSCONVERT_AI_URL`、`CSCONVERT_AI_MODEL`、`CSCONVERT_AI_KEY`。

API Key 用 **Windows DPAPI（CurrentUser 作用域 + 项目自定义熵）** 加密后落盘，配置文件里看到的是 `"apiKey": "dpapi:AQAAANCMnd8BFdER..."`，拿明文去别的机器或别的 Windows 账户都解不开。三点细节：

1. 老版本的明文 Key 读取时自动兼容，下次保存即加密；
2. `dpapi:` 前缀解不开（换了账户/机器）时按"未配置"处理，不会崩，重填即可；
3. Key 来自环境变量时**不写盘**，避免把临时 Key 固化进配置。

---

## 五、迁移策略：能替换的替换，替换不了的写进人工项

扫描阶段就把"专有能力"判成两类，报告里分两张表列出，不让它们悄悄消失：

| 原能力 | 判定 | 目标方案 |
|---|---|---|
| 水晶报表 / RDLC / Grid++ / FastReport / Stimulsoft | 替换 | EasyExcel（Excel）+ OpenPDF（PDF），不再依赖设计器文件 |
| `PrintDocument` / `PrintPreviewDialog` | 替换 | 页面「打印」按钮走浏览器打印（弹窗内联打印 CSS）；批量走服务端 PDF |
| MSChart / 图表控件 | 替换 | ECharts（检测到图表时自动加依赖与容器） |
| Office 自动化（`Interop`） | 替换 | EasyExcel / docx4j 或者调外部转换服务 |
| 邮件（`System.Net.Mail`） | 替换 | Spring `JavaMailSender` |
| 串口 / ActiveX / 语音 / Windows 服务 / 注册表 / Win32 P/Invoke | 人工 | 报告写明替代思路，代码不生成 |

报表和打印不是"识别一下就完事"，而是真的生成可用代码（`WriteExportArtifacts`）：

- `dto/ExportRequest.java`：标题 + 列定义 + 数据行
- `service/ExportService.java`：EasyExcel 写 xlsx；OpenPDF 写 pdf，中文用 `STSong-Light`，字体缺失自动回落 Helvetica（不抛异常）
- `controller/ExportController.java`：`POST /api/export/excel`、`POST /api/export/pdf`
- 前端页面右上角直接生成「打印 / 导出 Excel / 导出 PDF」三个按钮并接好接口

### SQL 方言自动转换（`Migration/SqlDialect.cs`）

做法是先给字符串字面量和注释"打码"成占位符，只在代码区替换，最后还原——否则 `'a@b.com'` 里的 `@` 会被当成参数，`'2020-01-01'` 里的连字符会被当函数名。

| 类别 | T-SQL | MySQL |
|---|---|---|
| 时间 | `GETDATE()` `SYSDATETIME()` | `NOW()` |
| 自增 | `SCOPE_IDENTITY()` `@@IDENTITY` | `LAST_INSERT_ID()` |
| 空值 | `ISNULL(a,b)` | `IFNULL(a,b)` |
| 长度 | `LEN` `DATALENGTH` | `CHAR_LENGTH` `LENGTH` |
| 条件 | `IIF(a,b,c)` | `IF(a,b,c)` |
| 拼接 | `CONVERT(varchar(10), t, 120)` | `DATE_FORMAT(t, '%Y-%m-%d')`（按 style 码映射） |
| 分页 | `TOP n` / `OFFSET..FETCH` | `LIMIT n` / `LIMIT..OFFSET` |
| 标识符 | `[dbo].[sys_user]` | `` `sys_user` `` |
| 参数 | `@name` | `#{name}` |
| 噪音 | `WITH(NOLOCK)` `SET NOCOUNT ON` `GO` | 删除 |

函数里带嵌套括号（`CONVERT(varchar(10), GETDATE(), 120)`）不能靠正则切参数，改用配对括号解析 + 参数切分。`EXEC` / `MERGE` / `PIVOT` / `OUTPUT` / `#临时表` / `@@ROWCOUNT` / `TRY_CAST` / `FORMAT` / `DATENAME` / 字符串 `+` 拼接 / `FOR XML` 无法等价改写，逐条记成 warning 写进报告，标"需人工确认"。

### UI 迁移（`Generation/VuePageWriter.cs`）

不做像素级还原，做控件语义映射：

| WinForms / WPF | Vue3 + Element Plus |
|---|---|
| `TextBox` / `PasswordBox` | `el-input`（密码框 `type="password"`，`:show-password`） |
| `ComboBox` | `el-select` + `el-option` |
| `CheckBox` / `RadioButton` | `el-checkbox` / `el-radio` |
| `DateTimePicker` | `el-date-picker` |
| `DataGridView`（含列定义） | `el-table` + `el-table-column`，列名取 `HeaderText`，字段取 `DataPropertyName`，取不到按首行数据推断 |
| `Button.Click` | `el-button`（按文本给主按钮上色）+ 方法调接口 |
| 多行 `TextBox` | `el-input type="textarea"` |

生成的是**完整 Vite 工程**（`index.html` / `vite.config.js` / `main.js` / `App.vue` 左侧菜单 / 路由 / axios 封装），`npm install && npm run build` 直接出 dist，不是几个孤立的 `.vue` 文件。

前端依赖版本全部**钉死**（vue 3.4.38 / vue-router 4.3.3 / element-plus 2.7.8 / axios 1.7.7 / vite 5.4.0 / @vitejs/plugin-vue 5.1.0）：迁移脚手架要的是"今天能装、明天还能装"，`^` 会在镜像源元数据不一致时解析失败。

### MVC 视图与 .NET Core（`Analysis/RazorAnalyzer.cs`、`Analysis/AspNetAnalyzer.cs`）

老的 WinForms/WPF 之外，两类 Web 工程也在支持范围内：

| 源工程特征 | 识别结果 | 处理方式 |
|---|---|---|
| `.csproj` 带 `System.Web.Mvc` | `AspNetMvc` | Controller 走约定路由 `{controller}/{action}`，返回 `ViewResult` 且无入参的 action 视为"打开页面"，不再当接口 |
| `.csproj` 带 `Microsoft.NET.Sdk.Web` / `AspNetCore` | `AspNetWebApi` | 默认 `api/{controller}`；继承 `Controller`、带 `[ApiController]` 的按特性路由 |
| `*.cshtml`（Views / Razor Pages） | 页面 | 解析成 `PageSpec`：表单字段、按钮、表格列、标题 |
| `Program.cs` 里的 `app.MapGet/MapPost(...)` | 接口 | 抽成 `ApiSpec`，`{id}` 自动补同名入参，DI 注入（Repository/Service/ILogger）自动跳过 |

具体行为：

1. **视图名带文件夹前缀**，`Views/Account/Login.cshtml` → 页面 `AccountLogin`，不同控制器下的同名视图不会打架。
2. **表单即页面**：`<form asp-action="Login">` 会去找已抽出的 `Login` 接口，命中就把真实路由（如 `/account/login`）写进前端按钮，页面不再重复生成同名接口（`ActionSpec.External = true`）。
3. **表格即列表**：`<th>` 列头 + `@item.X` 属性 → `el-table` 的列；拿不到属性名的中文列退化成 `field4`，留给人工对字段。
4. **路径变量还原**：`{id:int}` / `{id?}` 统一成 `{id}`，否则生成的 Spring `@GetMapping` 运行期匹配不上。
5. **路由冲突记人工项**：两个 action 落到同一个 `动词 + 路由` 时写进报告的"路由冲突"，不生成注定报错的映射。
6. **前端代理按真实路由生成**：MVC 迁移出来的接口是 `/account/login`，`vite.config.js` 的 proxy 会补上 `/account`，不再只有 `/api`。

---

## 六、生成物结构

```
out\java-demo\
├── pom.xml
├── src\main\java\com\example\his\
│   ├── Application.java
│   ├── common\Result.java
│   ├── controller\*.java          ← 路由由 C# 控件/ Action 推导
│   ├── controller\ExportController.java  ← 报表/打印替代：导出 Excel / PDF
│   ├── service\*.java             ← 方法体带 @AI-BEGIN 标记
│   ├── service\ExportService.java ← EasyExcel + OpenPDF
│   ├── dto\*.java                 ← 页面入参 / 接口入参 / ExportRequest
│   ├── model\*.java               ← C# 数据模型落成的 POJO（字段 + getter/setter）
│   ├── mapper\MigratedSqlMapper.java   ← 抽出的内联 SQL（已转 MySQL 方言）
│   └── service\*.java 里的 SQL 方法    ← 直接翻成 JdbcTemplate（update / queryForObject / queryForList）
├── src\main\resources\application.yml
├── frontend\                      ← 完整 Vite 工程，npm install && npm run build 即可
│   ├── index.html  vite.config.js  package.json
│   └── src\{main.js, App.vue, styles.css, api\http.js, router\index.js, views\*.vue}
└── reports\
    ├── report_*.md               ← 迁移评估：页面/接口/方言转换/已替换项/人工项
    ├── ai_translate_*.md         ← 每次翻译的成功/失败记录
    └── compile_errors.txt        ← 编译失败时的错误尾部
```

---

## 七、验证结果（本机实测）

三个样例工程全部跑通 `scan → gen → translate（本地 mock 模型）→ mvn compile`：

| 样例 | 扫描结果 | 生成文件 | 编译 |
|---|---|---|---|
| `samples/WinFormsDemo` | 2 窗体 / 4 事件 / 6 条 SQL / 1 服务类 / 1 打印 / 1 报表 | 24 | 通过 |
| `samples/WpfDemo` | 1 页面 / 2 事件 / 1 条 SQL / 1 服务类 | 17 | 通过 |
| `samples/WebApiDemo` | 3 接口 / 3 条 SQL | 17 | 通过 |
| `samples/MvcDemo`（net48 + MVC5 + cshtml） | 2 视图 / 4 事件 / 3 接口 | 20 | 通过，前端 `✓ built in 12.93s` |
| `samples/NetCoreDemo`（net8 + Web API + Minimal API + cshtml） | 1 视图 / 2 事件 / 8 接口 | 22 | 通过 |

MVC 样例的实际迁移结果（`D:\convert-out\mvc-demo`）：

```java
// AccountController 三个 action 原样保留路径，verb 也没变
@PostMapping("/account/login")   login(@RequestParam(required = false) String userName, ...)
@GetMapping("/account/list")     list(@RequestParam(required = false) String keyword)
@PostMapping("/account/query")   query(@RequestParam(required = false) String keyword)
```

前端按钮直接打这三个地址：`AccountLogin.vue` 的「登录」→ `POST /account/login`，「取消」→ `GET /account/list`；`AccountList.vue` 的「查询」→ `GET /account/list`，表格 4 列取自 `<th>`。

.NET Core 样例（`D:\convert-out\core-demo`）Minimal API 与特性路由混合工程，抽出来的是：

```
GET /api/products        POST /api/products
GET /api/products/{id}   PUT  /api/products/{id}   DELETE /api/products/{id}
POST /api/auth/login     GET /api/health           GET /api/orders/{id}
```

`HomeController.Index/About` 返回 `IActionResult`，被正确判成"视图"没当接口（否则两个都会算成 `/api/home`，路由冲突）。

启动实测：`mvn spring-boot:run` 起服务后请求 `/account/list`，日志里抛的是 `TODO: 待翻译 list`——说明请求已经穿过 Spring 路由匹配、参数绑定，落到对应 service 方法，剩下的是 AI 翻译步（未配模型时服务体保持 TODO 桩）。

迁移后的页面实拍（`out\migrated-main.png` / `out\migrated-login.png`，用生成的前端跑 `vite build` + `vite preview` 后无头浏览器截图）：左侧菜单对应两个 WinForms 窗体，表格 4 列取自 `DataGridView` 的 `HeaderText`，右上角「打印 / 导出 Excel / 导出 PDF」是替代原 `PrintDocument` 与报表后生成的按钮。

WinForms 样例的 6 条 T-SQL 全部自动转成功（原文 → 结果各留一份对照在报告里）：

```sql
-- 原：SELECT TOP 100 ... WHERE lock_time > DATEADD(DAY, -30, GETDATE()) AND ISNULL(real_name,'未知')<>''
-- 转：SELECT ... FROM `sys_user` u WHERE ... DATE_ADD(NOW(), INTERVAL -30 DAY) ... LIMIT 100
-- 原：CONVERT(varchar(10), lock_time, 120) = CONVERT(varchar(10), GETDATE(), 120)
-- 转：DATE_FORMAT(lock_time, '%Y-%m-%d') = DATE_FORMAT(NOW(), '%Y-%m-%d')
```

前端另跑 `npm install && npm run build`，实测 `✓ built in 14.75s`，产出 `dist/`（含 MainForm / LoginForm 两个懒加载分块）。

**一个必须知道的环境坑**：Vite/Rollup 会把工程路径当 URL 解析，**输出目录里带 `#` 号（比如 `D:\C#ConvertJava\out\...`，项目自己名字就带 `#`）时 `npm run build` 必挂**，报 `Failed to resolve import "/src/main.js"`，把 `index.html` 改成相对路径也救不回来。此时 `gen` 会在结尾打印提示：

```
提示：输出路径含 # 号，前端 Vite 构建会失败，建议输出到不含 # 的目录
```

把 `--out` 换到 `D:\convert-out\java-demo` 这类干净路径即可正常构建（本文实测就在这个路径下做的前端构建）。Java 侧不受影响，含 `#` 路径下 `mvn compile` 照样通过。

图形界面（`CsConvertGui.exe`）也用真实窗口跑过一遍同一套流程，日志实录：

```
14:50:14  源工程：WinFormsDemo（WinForms）
14:50:14  页面/窗体：2，事件：4，接口：0，内联 SQL：5
14:50:46  生成 15 个文件 -> D:\C#ConvertJava\out\java-gui
14:50:51  翻译完成：成功 4 / 失败 0 / 共 4
14:51:00  编译校验：通过
```

没有真实模型时用本地 mock 验证链路：

```powershell
python tools\mock_llm.py 18090
csconvert.exe translate --out out\java-demo --provider custom --url http://127.0.0.1:18090 --model mock-coder
```

---

## 八、已知限制

1. **UI 迁移是语义映射，不是像素还原**：布局容器、自定义绘制（`OnPaint`）、第三方控件重写量最大；生成的页面改起来比白纸快，但不能指望零改动。
2. **方言转换有边界**：`EXEC` / `MERGE` / `PIVOT` / `OUTPUT` / `#临时表` / `TRY_CAST` / `FOR XML` 这类没有等价物，只记 warning 并标"需人工确认"，不会瞎改。
3. **SQL 方法转译认形状**：`ExecuteNonQuery/ExecuteScalar/ExecuteReader + new T{...}` 这几种能直出 JdbcTemplate；多表 JOIN 后字段名对不上、`EXEC` 存储过程、事务/批量这些仍会落到模型或人工。
4. **替代方案是"给代码"不是"给版式"**：报表替换生成的是导出接口 + 导出按钮，原来水晶报表的排版（分组、页眉页脚、子报表）要按字段重排一遍。
5. **方法体注释后的原文是给模型看的**，不做语义校验；模型给出的代码以编译通过为最低门槛，业务正确性仍需 golden test 双跑。
6. **大文件未拆分**：单方法超过上下文预算时会被截断，需要手工拆分后再翻。
7. ASP.NET 的 `RoutePrefix` + 特性路由已支持；MVC 约定式路由按 `{controller}/{action}` 推导，`RouteConfig` 里自定义的规则不解析。
8. **Razor 只抽"看得见的东西"**：`@if/@foreach` 的分支逻辑、`Html.Partial`、Tag Helper 的动态属性不翻译，页面按静态结构生成，交互逻辑留给后续 AI 补。
9. **输出路径含 `#` 时前端构建会失败**（Vite/Rollup 的路径解析限制），`gen` 会打印提示，换干净路径即可。
10. 生成的数据库脚本目前只做到"SQL 语法转换"，**表结构、索引、数据不迁**——那部分继续用 DBConvertDB。

---

## 九、与 DBConvertDB 的关系

同一套思路的两个落点：DBConvertDB 解决"数据搬过去"，本项目解决"代码搬过去"。

- 框架对齐：.NET Framework 4.8 + C# 7.3，同样用 `Microsoft.NETFramework.ReferenceAssemblies` 在无 VS 的机器上构建。
- 流程对齐：都先出**只读评估报告**（DBConvertDB 的 `plan`，本项目的 `scan`），再动真格。
- 安全对齐：AI Key 同样用 Windows DPAPI（CurrentUser）加密后落盘。
- 形态对齐：都有 WPF 图形界面，命令行作为批量和自动化的补充。

## 十、目录

```
D:\C#ConvertJava\
├── Directory.Build.props          net48 / C#7.3 / 绑定重定向，统一在此
├── CSharpConvert.sln
├── src\CsConvert.Core\            分析、生成、AI、校验（两个入口共用）
├── src\CsConvert.Gui\             WPF 图形界面
├── src\CsConvert.Cli\             命令行入口
├── samples\{WinFormsDemo, WpfDemo, WebApiDemo, MvcDemo, NetCoreDemo, ServiceDemo}
├── tools\mock_llm.py              OpenAI 兼容 mock，验证 translate 链路
├── tools\mock_fixer.py            假模型：验证编译自愈链路
└── out\                           扫描/生成产物（可随时删掉重建）
```

---

## 十一、把"人工改"压到最低：规则转译 + 事件转前端 + 编译自愈

目标很简单：**能确定语义的不花 token，编译报错也不用人去看**。三层依次兜底，任何一层拿不准就往下走，最后才是模型。

### 1）规则转译器（`Translation/CSharpToJava.cs`）

不调模型，纯语法改写。原则是"宁可漏转，不可转错"：转完还要过一遍残留检查，只要还留着一个 C# 记号，就整段降级交回模型。

| 类别 | 自动转换 |
|---|---|
| 类型 | `string/bool/decimal/object/DateTime`、`T[]`、`List<T>`、`Dictionary<K,V>`、`HashSet<T>` |
| 集合 | 声明与 `new`、`.Add/.AddRange/.RemoveAt/.Insert/.ElementAt/.Count/.Contains/.Clear`、字典索引器 `d[k]` ↔ `get/put`、`.ContainsKey/.Keys/.Values` |
| 循环 | `foreach`（集合 / 数组 / 字典 entrySet）→ `for (T x : ...)` |
| LINQ | `.Where().Select().ToList()`、`.Where().ToList()`、`.Select().ToList()`、`.Any()`、`.All()`（数组自动套 `Arrays.stream`） |
| 分支 | `switch/case/default` 原样保留（本身合法） |
| 空值 | `?.` → 三元判空，`??` → `(a != null ? a : b)` |
| 字符串 | `IsNullOrEmpty/IsNullOrWhiteSpace`、`Format`、`Trim/Substring/Split/Replace/ToUpper...`、`$"..."` 插值、`==` 字符串比较自动改 `equals`（含 `Objects.equals`） |
| 数值/异常/日志 | `int.Parse` 系列、`Convert.ToXxx`、`Console.*`、常见异常类型 |
| 变量 | `var x = 字面量 / new X() / 已知变量` 能定类型就补显式类型 |

反过来，下面这些**直接判死交模型**（转了也编译不过或有语义差）：`async/await`、`yield`、`using(...)`、`DataTable/SqlCommand/SqlConnection`、`HttpClient/Registry`、`File./Directory./Path.`、`Math.Round`、`out/ref`、`nameof`、`.ToString()`、`decimal`、复杂 LINQ（`OrderBy/GroupBy/Join`）、界面控件与字段、MVC 的 `ViewBag/View()/RedirectToAction/ModelState/Request/Response`。

### 2）界面事件直接判给前端

方法体里出现 `MessageBox`、`Txt*/Btn*/Dgv*`、`this.`、`_service` 字段这类"只在界面上成立"的引用时，不再硬翻成服务端方法，而是生成"原逻辑已迁到前端页面"的注释桩，并按返回类型给 `return null/false/0`。这样既不会编译失败，也把真正要人写的地方标清楚。

### 3）编译自愈（`Ai/CompileFixer.cs`）

`mvn compile` 失败 → 解析 `[ERROR] 文件:[行,列] 消息`（兼容 Maven 在 Windows 上的 `/D:/...` 写法，路径对不上还会按文件名回找）→ 每轮最多 4 个文件、每个 7000 字符回喂模型 → 只接受"像完整 Java 文件"的返回 → 覆盖写 → 再编译，最多 N 轮，没改动就停。

```powershell
csconvert translate --out D:\convert-out\demo --fix 2      # 翻译后自动自愈 2 轮
csconvert translate --out D:\convert-out\demo --fix 0      # 只翻译，不自愈
csconvert translate --out D:\convert-out\demo --force      # 忽略已翻标记，重翻一遍
csconvert repair    --out D:\convert-out\demo --rounds 3   # 只对已有工程自愈
```

### 4）实测：完全不接模型（`--url http://127.0.0.1:1`）

六个样例都用"模型地址不可达"跑，也就是说下面这些全是规则引擎干出来的：

| 样例 | 待翻译 | 规则 | SQL 转译 | 事件转前端 | 失败 | 自动翻译率 | `mvn compile` |
|---|---|---|---|---|---|---|---|
| `ServiceDemo`（新增） | 16 | 14 | 0 | 2 | 0 | **100%** | 通过 |
| `WinFormsDemo` | 13 | 0 | 6 | 4 | 3 | **76%** | 通过 |
| `WpfDemo` | 4 | 0 | 0 | 3 | 1 | 75% | 通过 |
| `NetCoreDemo` | 9 | 1 | 0 | 5 | 3 | 66% | 通过 |
| `MvcDemo` | 4 | 1 | 0 | 0 | 3 | 25% | 通过 |
| `WebApiDemo` | 3 | 0 | 0 | 0 | 3 | 0%（配模型后 100%） | 通过 |

`ServiceDemo` 里 `BillingService.java` 的实际产物（无模型、零 token）：

```java
public List<String> splitTags(String text) {
    return java.util.Arrays.stream(text.split(java.util.regex.Pattern.quote(",")))
            .filter(t -> t.length() > 0).map(t -> t.trim())
            .collect(java.util.stream.Collectors.toList());
}

public List<String> cleanTags(List<String> tags) {
    List<String> result = new java.util.ArrayList<>();
    for (String t : tags) {
        if (!(t == null || (t).trim().isEmpty())) {
            result.add(t.trim());
        }
    }
    return result;
}
```

剩下失败的那几个方法，失败原因是 SqlConnection/DataTable、`ViewBag`、`async` 这类"Java 里没有对应物"的写法，报告里逐条写明理由，交给模型或人工，不假装成功。

### 5）数据库方法：`SqlConnection` 直出 `JdbcTemplate`

`using (SqlConnection)` + `SqlCommand` + `AddWithValue` + `ExecuteNonQuery/ExecuteScalar/ExecuteReader` 这一套形状固定，规则直接出 Java，不花 token：

| C# 写法 | 生成的 Java |
|---|---|
| `cmd.ExecuteNonQuery()` | `jdbcTemplate.update(sql, 参数...)` |
| `cmd.ExecuteScalar()` | `jdbcTemplate.queryForObject(sql, Integer.class, 参数...)` |
| `ExecuteReader()` + `new Account{...}`（单行） | `queryForList` → 取第 0 行 → setter 组装 |
| `ExecuteReader()` + `while(reader.Read())` | `queryForList` → for 组装 `List<Account>` |

顺带把四件事一起做掉：T-SQL→MySQL 方言（`GETDATE()→NOW()`、`TOP 100→LIMIT 100`、`ISNULL→IFNULL`、`[dbo].[x]→\`x\``、`CONVERT(...,120)→DATE_FORMAT`）、`@name` 按 `AddWithValue` 的顺序换成 JDBC 的 `?`、`reader["col"]` 按目标字段类型生成强转、`conn.Open()/using` 这类管道代码直接消失。

实拍（WinForms 样例，无模型、零 token）：

```java
public Account findByLoginName(String loginName) {
    List<Map<String, Object>> rows = jdbcTemplate.queryForList(
            "SELECT id, login_name, password, locked FROM sys_user WHERE login_name = ? AND deleted = 0", loginName);
    if (rows.isEmpty()) return null;
    Map<String, Object> row = rows.get(0);
    Account bean = new Account();
    bean.setId(((Number) row.get("id")).intValue());
    bean.setLoginName(String.valueOf(row.get("login_name")));
    bean.setLocked(((Number) row.get("locked")).intValue() != 0);
    return bean;
}
```

业务服务类会自动带上 `@Autowired private JdbcTemplate jdbcTemplate;`（`mybatis-plus-boot-starter` 已经引入 spring-jdbc，Bean 由 Spring Boot 自动配置）。

### 6）模型类落成 POJO

以前扫描报"模型类：1"却从不生成，`new Account{...}` 在 Java 侧没有对应类，方法必然编译不过。现在按 `ModelSpec` 生成 `model/Account.java`（字段 + getter/setter，`int→Integer`、`DateTime?→LocalDateTime`、`decimal→BigDecimal`），并把类名登记进类型表，业务方法签名才敢写 `Account` 而不是退化成 `Object`。

### 7）翻不动的都交给 AI

规则、SQL 转译、界面判定都没拿下的方法，一律走模型，提示词里带上"规则为什么放弃"的原因。没有模型时保留 `TODO` 桩并在报告里记 `FAIL + 原因`，不假装成功。

用 `tools/mock_llm.py`（对所有请求回 `return null;`）验证过这条链路：

```
模型翻译 PatientApiService.java :: list（命中不可自动转换的写法：\b_\w+\s*[\.=]）
完成：规则 0 / SQL 0 / 前端 0 / 模型 3 / 失败 0 / 共 3
自动翻译率：100%（3/3），其中 0 个未花 token
编译校验：通过
```

`WebApiDemo` 那 3 个委托方法（`_repo.Search(...)`）全靠模型填完并编译通过，说明"规则拿不准 → 模型"这一步是真接通了。
### 8）自愈链路怎么验证的

机器上没有可用模型，所以用 `tools/mock_fixer.py` 起一个假模型：它从提示词里认出文件名，把预置的"正确版本"原样返回。往生成工程里塞一行 `return NOT_DEFINED_NAME;` 造编译错误后：

```
第 1 轮自愈：发现 2 条错误，涉及 1 个文件
已重写 BillingService.java
结果：编译通过，轮次 1，重写文件 1
```

这条链路（报错解析 → 组提示 → 覆盖写 → 复编）是真跑通的，不是"代码写了没试"。
