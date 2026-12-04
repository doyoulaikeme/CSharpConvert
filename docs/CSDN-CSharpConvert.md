# .NET 老项目迁移 Spring Boot 实战：WinForms / WPF / Web API 自动生成 Java + Vue3

> 适用人群：手上维护着十年以上的 C# 老系统、被要求"新版本走 Java + 信创"的后端同学。
> 环境：Windows 10/11 + .NET Framework 4.8（系统自带）；生成物编译需要 **JDK 8 或 17** + **Maven 3.6+**。
> 本文用的工具是开源的 **CSharpConvert**（MIT，WPF 桌面 + 命令行），下面所有命令和数字都是本机实测。

## 前言：为什么不用"把 cs 丢给 AI"这一招

我见过太多这样的做法：打开对话窗口，把 `OrderService.cs` 粘进去，说"帮我翻译成 Java"。产出看着挺像，但没人敢合进主干——因为：

1. **分层和命名全变了**。接口、DTO、Mapper 的边界是模型临时决定的，评审没法对齐。
2. **说不清哪一行是机器猜的**。出了问题无法定位是翻译错还是原逻辑就错。
3. **量太大**。一个中等子系统几百个业务方法，逐个粘对话窗口，人先崩。

正确顺序反过来：**确定的部分用模板和规则做完，把不确定的部分标出来，最后才让模型填那几个洞。** 这就是 CSharpConvert 的思路。

![CSharpConvert 主界面](https://cdn.jsdelivr.net/gh/doyoulaikeme/CSharpConvert@main/docs/screenshot-main.png)

> 图片若显示不出来，把本地 `docs/screenshot-main.png` 上传到 CSDN 图床替换。

## 一、能力边界：四类源工程，难度差很远

| 源工程 | 难度 | 实际表现 |
|---|---|---|
| ASP.NET Web API | 最易 | Controller → `@RestController` 基本 1:1，路由/动词/入参直接映射 |
| WPF | 中 | MVVM 天然分层，`Binding`/`Command` 对应 Vue 的 `v-model`/方法 |
| WinForms | 最难 | 逻辑与 UI 事件混写，得先把逻辑下沉到 Service 再迁 |
| WebForms | 不建议 | PostBack / ViewState 在 Java 侧没有对应物，重写比迁移便宜 |

**它不做整项目一键机器翻译**。理由很实际：没人愿意接手"能跑但没人看得懂"的 Java；而且 C# 和 Java 长得像，反而容易掩盖语义差异（属性事件、`async/await`、LINQ、EF 变更跟踪、`decimal` 精度）。

## 二、环境准备（这一步最容易翻车）

| 组件 | 要求 | 说明 |
|---|---|---|
| .NET Framework | 4.8 | Win10/11 自带；Win7 SP1 需装 |
| JDK | **8 或 17**，与目标栈一致 | 目标 `java8` → JDK8；`java17` → JDK17 |
| Maven | 3.6+ | 第 4 步编译校验要用，没有它无法自愈 |

装完确认：

```powershell
java -version
mvn -v
```

**JDK 版本必须和目标栈对齐**，这是最常见的失败原因：选 `java17`（Spring Boot 3.2）却用 JDK8 编译，必然一屏 `invalid target release: 17`。

## 三、安装 + 五分钟跑通

三种形态，同一份二进制：

| 形态 | 文件 | 体积 | 场景 |
|---|---|---|---|
| 常规安装包 | `CSharpConvert-Setup-1.0.0.exe` | 6.6 MB | 已有 .NET 4.8 |
| 内置运行时 | `CSharpConvert-Setup-1.0.0-with-dotnet48.exe` | 122 MB | Win7 SP1、内网无外网 |
| 便携版 | `CSharpConvert-win-x64-v1.0.zip` | 7.8 MB | 解压双击 `启动.bat`，不写注册表 |

装完**先跑样例，别急着上自己的项目**。`samples\ServiceDemo` 不接任何模型也能 100% 翻完并编译通过，用来确认"环境没问题、链路是通的"：

```powershell
cd C:\Program Files\CSharpConvert
csconvert.exe scan samples\ServiceDemo --out D:\convert-out\ir.json
csconvert.exe gen samples\ServiceDemo --out D:\convert-out\demo --stack java8 --package com.example.demo
csconvert.exe translate --out D:\convert-out\demo --url http://127.0.0.1:1 --model none --fix 0
```

输出：

```
页面/窗体：1，事件：2，接口：0，内联 SQL：0
服务类：1，模型类：0，无法自动转换：0
完成：规则 14 / SQL 0 / 前端 2 / 模型 0 / 失败 0 / 共 16
自动翻译率：100%（16/16），其中 16 个未花 token
编译校验：通过
```

注意 `--url http://127.0.0.1:1` 这个写法：故意指向一个不可达的地址，等于**强制禁用模型**。能跑通说明全是规则引擎干的活。

## 四、四步流程：扫描 → 生成 → 翻译 → 校验

界面上的按钮顺序就是 ①②③④，命令行一一对应。

### 第 1 步：扫描（只读，不动源工程）

```powershell
csconvert.exe scan D:\OldHIS\HIS.Web --out D:\convert-out\ir.json
```

产出中间表示（IR）和一份迁移评估报告：多少页面、多少事件、多少条内联 SQL、哪些能力**只能人工**（串口、ActiveX、Win32 P/Invoke、Windows 服务……）。

**建议任何项目都先跑这一步再决定要不要迁**，几十秒出结论，比开会讨论一周有用。

### 第 2 步：生成骨架

```powershell
csconvert.exe gen D:\OldHIS\HIS.Web --out D:\convert-out\his-java --stack java8 --package com.his
```

生成的是**完整可编译的工程**，不是几个孤立文件：

```
his-java\
├── pom.xml
├── src\main\java\com\his\
│   ├── Application.java
│   ├── common\Result.java
│   ├── controller\*.java          ← 路由由 C# 控件 / Action 推导
│   ├── controller\ExportController.java  ← 报表/打印替代：导出 Excel / PDF
│   ├── service\*.java             ← 方法体带 @AI-BEGIN 标记
│   ├── dto\*.java
│   ├── model\*.java               ← C# 数据模型 → POJO
│   └── mapper\MigratedSqlMapper.java
├── src\main\resources\application.yml
├── frontend\                      ← 完整 Vite 工程，npm install && npm run build 直接出 dist
│   └── src\{main.js, App.vue, api\http.js, router\index.js, views\*.vue}
└── reports\
    ├── report_*.md                ← 迁移评估：页面/接口/方言转换/已替换项/人工项
    ├── ai_translate_*.md
    └── compile_errors.txt
```

服务方法体里会留一个标记区，**翻译只改标记之间**，标记外一个字不动：

```java
public Object login(LoginFormRequest req) {
    // @AI-BEGIN login
    // 原始 C#: btnLogin_Click（btnLogin.Click）
    // private void btnLogin_Click(...) { ... }   ← 整段原文以注释保留，供模型阅读
    // @AI-END login
}
```

好处很实在：重新 `gen` 不会冲掉已翻译代码；想重翻一个方法就 `--only login`；模型返回垃圾就整段丢弃保留 TODO，不会把工程写坏。

### 第 3 步：翻译

```powershell
# 不接模型（纯规则），先看自动翻译率
csconvert.exe translate --out D:\convert-out\his-java --url http://127.0.0.1:1 --model none --fix 0

# 接豆包方舟
csconvert.exe translate --out D:\convert-out\his-java --provider ark --key 你的key --model doubao-seed-1-6-250615 --fix 1
```

`--fix N` 表示编译失败自动自愈 N 轮；`--force` 忽略已翻标记重翻；`--only 方法名` 只翻一个。

### 第 4 步：校验

```powershell
csconvert.exe verify --out D:\convert-out\his-java --timeout 240
```

失败会把 Maven 报错尾部写进 `reports\compile_errors.txt`。

## 五、实测：不接模型能翻多少

六个样例全部用"模型不可达"跑，也就是下面这些数字全是**规则引擎**的产出：

| 样例 | 待翻译 | 规则 | SQL 转译 | 事件转前端 | 失败 | 自动翻译率 | `mvn compile` |
|---|---|---|---|---|---|---|---|
| `ServiceDemo` | 16 | 14 | 0 | 2 | 0 | **100%** | 通过 |
| `WinFormsDemo` | 13 | 0 | 6 | 4 | 3 | **76%** | 通过 |
| `WpfDemo` | 4 | 0 | 0 | 3 | 1 | 75% | 通过 |
| `NetCoreDemo` | 9 | 1 | 0 | 5 | 3 | 66% | 通过 |
| `MvcDemo` | 4 | 1 | 0 | 0 | 3 | 25% | 通过 |
| `WebApiDemo` | 3 | 0 | 0 | 0 | 3 | 0%（配模型后 100%） | 通过 |

零 token 的真实产物（`ServiceDemo` 的 `BillingService.java`）：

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

数据库方法也能直出 `JdbcTemplate`（`using(SqlConnection)` + `SqlCommand` + `AddWithValue` 那一套固定形状）：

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

顺带做掉的四件事：T-SQL→MySQL 方言（`GETDATE()→NOW()`、`TOP 100→LIMIT 100`、`ISNULL→IFNULL`、`[dbo].[x]` 改成反引号标识符、`CONVERT(...,120)→DATE_FORMAT`）、`@name` 按 `AddWithValue` 顺序换成 JDBC 的 `?`、`reader["col"]` 按目标类型强转、`conn.Open()/using` 直接消失。

## 六、AI 配置（可选，不配也能用）

配置文件在 `%APPDATA%\CsConvertJava\ai.json`，默认连本地 Ollama（`http://127.0.0.1:11434`，`qwen2.5-coder:14b`）：

```powershell
csconvert.exe ai init      # 生成配置
csconvert.exe ai test      # 探活
csconvert.exe ai models    # 拉模型列表
```

内置预设：`ollama` / `lmstudio` / `vllm` / `ark`（豆包方舟）/ `deepseek` / `siliconflow` / `dashscope` / `zhipu` / `openai` / `custom`，也能用环境变量覆盖：`CSCONVERT_AI_PROVIDER` / `CSCONVERT_AI_URL` / `CSCONVERT_AI_MODEL` / `CSCONVERT_AI_KEY`。

Key 用 **Windows DPAPI（CurrentUser + 项目熵）** 加密落盘，配置里是这样的：`"apiKey": "dpapi:AQAAANCMnd8BFdER..."`，拷到别的机器或别的账户都解不开。

**内网、涉密、甲方不允许代码出网的项目，直接不配模型**，纯规则那条路照样跑完四步。

## 七、踩坑记录

**① 输出目录带 `#` 号，前端 `npm run build` 必挂。**
Vite/Rollup 会把工程路径当 URL 解析，报 `Failed to resolve import "/src/main.js"`，改相对路径也救不回来。所以 `--out` 一定要用干净路径（如 `D:\convert-out\...`）。`gen` 会主动提示：

```
提示：输出路径含 # 号，前端 Vite 构建会失败，建议输出到不含 # 的目录
```

Java 侧不受影响，含 `#` 路径下 `mvn compile` 照样过。

**② `mvn compile` 提示 `invalid target release: 17`**
JDK 版本和目标栈不匹配。`--stack java17` 必须配 JDK17。

**③ 生成的中文列名叫 `field4`**
`DataGridView` 的 `HeaderText` / `DataPropertyName` 拿不到时的兜底。源工程本来就是设计器拖出来的，只能人工对字段——这一点没辙。

**④ `ViewBag` / `RedirectToAction` 一律判死**
`ViewBag` 在 Java 侧没有对应物，规则直接交模型/人工；`<form asp-action="Login">` 这种能映射到真实路由的，会把路由写进前端按钮，不会重复生成同名接口。

**⑤ 界面事件被"判给前端"了，Java 那边是空方法**
这是设计如此：方法体里出现 `MessageBox`、`Txt*/Btn*/Dgv*`、`this.`、`_service` 这类"只在界面上成立"的引用时，不硬翻成服务端方法，而是生成"原逻辑已迁移到前端页面"的注释桩，并按返回类型 `return null/false/0`。这样不会编译失败，也把要人写的地方标清楚了。

## 八、边界清单

1. UI 是**语义映射，不是像素还原**：自定义绘制（`OnPaint`）、第三方控件、复杂布局改动量最大。
2. 方言转换有边界：`EXEC` / `MERGE` / `PIVOT` / `OUTPUT` / `#临时表` / `TRY_CAST` / `FOR XML` 只记 warning，标"需人工确认"，不瞎改。
3. 报表替换是"给代码不是给版式"：水晶报表/Grid++/FastReport 判定为替换，生成导出接口 + 导出按钮（EasyExcel / OpenPDF），原版式要按字段重排。
4. 模型产出的代码以编译通过为最低门槛，业务正确性需 golden test 双跑。
5. 单方法超上下文预算会被截断，需先拆方法。
6. Razor 只抽静态结构，`@if/@foreach`、`Html.Partial`、Tag Helper 动态属性不翻译。
7. **表结构、索引、数据不迁**——那部分用另一个工具（DBConvertDB）。

## 九、资源

- 仓库（MIT）：`https://github.com/doyoulaikeme/CSharpConvert`
- 发布包：常规安装包 6.6 MB / 内置运行时 122 MB / 便携版 7.8 MB；SHA-256 见仓库 `docs/SHA256SUMS.txt`
- 文档：`README.md`（架构、命令、验证结果）、`docs/使用说明.html`、`docs/风险提示.html`
- 姊妹项目：`DBConvertDB`（12 种数据库互迁 + 校验）

**风险提醒（务必看）**：源码会发送到你配置的模型服务（配了云端才会有），内网项目请用本地模型或不配；生成目录会被覆盖写，别指向有手工改动的目录；安装包未签名，杀软可能误报；编译通过不等于业务正确。

---

*本文为原创，转载请注明出处。文中自动翻译率、编译结果均为本机实测数据，样例工程随仓库提供，可自行复现。*