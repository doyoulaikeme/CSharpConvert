# CSharpConvert v1.0.0 — .NET 遗留代码转 Java / Spring Boot

发布日期：2026-12-04

把 WinForms、WPF、ASP.NET（Web API / MVC）、.NET Core 工程读成中间表示，生成 Spring Boot + Vue3 骨架，再把业务方法体逐方法翻成 Java，最后用 Maven 编译校验。规则优先，规则翻不动的交给模型。

## 本次发布内容

- 目标框架 .NET Framework 4.8（C# 7.3），Windows 10/11 自带运行时；Win7 SP1 需安装 4.8。
- 两个入口共用一套 Core：`CsConvertGui.exe`（WPF）与 `csconvert.exe`（CLI，scan / gen / translate / repair / verify / ai）。
- 目标栈：`java8` = Spring Boot 2.7.18 + Java 8；`java17` = Spring Boot 3.2.5 + Java 17；持久层 MyBatis-Plus，前端 Vue3 + Element Plus。
- 规则转译优先：类型/集合/字符串/日期/事件等按规则改写，只有拿不准的才调模型；翻译完自动 `mvn compile`，失败可自愈 N 轮。
- 内联 T-SQL 自动改写为 MySQL 方言；WinForms/WPF 控件树按模板生成 Vue 页面，事件直接打后端接口；Razor / cshtml 抽静态结构。
- AI 可选：默认本地 Ollama，预设 10 家服务商，Key 用 Windows DPAPI 加密存 `%APPDATA%\CsConvertJava\ai.json`。
- 应用图标为 `{C → J}` 视觉：深蓝到亮蓝渐变圆角方块，C 白色、J 琥珀色，中间一支白色箭头；16 / 24 / 32 / 48 / 64 / 128 / 256 七个尺寸分别绘制（小尺寸放大字母、去掉箭头保证像素清晰），已嵌入两个 exe、WPF 窗口标题栏、任务栏与安装包。

## 获取与运行

| 形态 | 文件 | 体积 | 适用 |
|---|---|---|---|
| 常规安装包 | `CSharpConvert-Setup-1.0.0.exe` | 6.56 MB | 已有 .NET 4.8；装到 `Program Files`，带开始菜单/桌面快捷方式与卸载 |
| 内置运行时安装包 | `CSharpConvert-Setup-1.0.0-with-dotnet48.exe` | 122.16 MB | Win7 SP1、内网无外网，缺运行时自动安装 |
| 便携版 | `CSharpConvert-win-x64-v1.0.zip` | 7.78 MB | 免安装，解压双击 `启动.bat` |

三个文件的 SHA-256 与体积记在同目录的 `SHA256SUMS.txt`，校验方式：

```powershell
Get-FileHash .\CSharpConvert-Setup-1.0.0.exe -Algorithm SHA256
```

安装包由 Inno Setup 6 构建，脚本在 [installer/CSharpConvert.iss](../installer/CSharpConvert.iss)：

```powershell
ISCC.exe installer\CSharpConvert.iss
ISCC.exe /DBUNDLE_DOTNET installer\CSharpConvert.iss
```

从源码构建与发布：

```powershell
dotnet build CSharpConvert.sln -c Release
.\publish.ps1              # 产物在 dist\
```

运行环境：.NET Framework 4.8；编译生成物需要 JDK（8 或 17，与栈一致）与 Maven 3.6+；构建环境 .NET SDK 5.0 及以上。

## 发布包内文档

- `快速上手.txt`：30 秒上手与三条底线。
- `使用说明.html`：界面与四步流程、CLI 参数、生成物结构、AI 配置、常见问题，含界面截图。
- `风险提示.html`：源码外发、生成代码质量、输出覆盖、方言降级、环境依赖、许可证等风险清单。
- `samples\`：6 个可试跑的 C# 样例工程（WinForms / WPF / Web API / MVC / .NET Core / Service）。

## 已知限制

- UI 迁移是语义映射，不是像素还原；自定义绘制、第三方控件、复杂布局改动量最大。
- `EXEC` / `MERGE` / `PIVOT` / `OUTPUT` / `#临时表` 等 T-SQL 无等价物，只记 warning，需人工处理。
- 跨语法家族的过程/函数/触发器、Razor 的 `@if/@foreach` 分支逻辑不翻译。
- 单方法超过上下文预算会被截断，需要先拆方法。
- 表结构、索引、数据不迁，那部分交给 DBConvertDB。
- 并行度固定为 1，按方法串行翻译。

## 许可证

MIT License，详见 [LICENSE](../LICENSE)。