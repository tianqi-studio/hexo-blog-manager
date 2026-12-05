# Hexo 博客本地管理

一个面向 Windows 的 Hexo 博客本地可视化管理工具。不用再敲 `hexo` 命令、不用手动打开编辑器改 front-matter，点点鼠标就能写文章、管草稿、跑命令、改 Butterfly 配置，一键发布到 GitHub Pages。

基于 **C# WPF / .NET 10**，零第三方 NuGet 依赖（没有 MVVM 框架、没有 YAML 库、没有 Octokit），单文件发布后是一个 exe，双击即用。

![站点与目录](docs/screenshots/01-site.png)

## 功能

### 1. 博客目录管理
- 选择 Hexo 博客根目录，自动校验 `_config.yml` 与 `source/_posts` 是否存在
- **多博客档案**：每个博客一条档案，路径与该博客的 GitHub 发布配置绑在一起；切换档案时仓库名、Token 一并切换，不会把 A 站推到 B 仓库
- 档案可以重命名成「主站」「笔记站」这类好认的名字，也可以从列表移除（只删记录，不动磁盘文件）
- 记住上次的路径，下次打开自动加载
- 「最近打开」菜单列出用过的博客目录，一键切换（目录不存在也会列出来，点了给明确提示）
- 选到 `source` 子目录这类常见错误时，直接告诉你正确的根目录在哪
- 中文路径、带空格路径全部支持（内部统一用 `cmd.exe /c "chcp 65001>nul && 命令"` + Unicode 工作目录）
- 启动自检 Node / hexo-cli / 博客内 hexo 版本
- 顺带检查新版本（只发一个只读请求，不上传任何信息），有新版本时给出下载入口

### 2. 内容管理（文章 / 草稿 / 页面）
![内容管理](docs/screenshots/02-posts.png)

- 三类内容分开管理，顶部一键切换：**文章**（`source/_posts`，会生成到站点）、**草稿**（`source/_drafts`，默认不生成）、**页面**（`source` 下的独立页面，新建为 `名称/index.md`）
- 草稿写完后「更多 → 发布草稿」，文件自动移到 `_posts` 并补齐 `date`，不需要 `hexo publish`
- 列表展示标题、创建/更新日期、标签、分类、置顶、评论开关、文件名
- 按标题 / 标签 / 分类 / 文件名搜索
- **点列头排序**：日期、标题、标签、文件名都能排，升降序切换，选择会记住
- **批量操作**：Shift / Ctrl 多选后一次改标签、分类、置顶、评论。批量修改**不动 `updated` 字段**，否则改个标签就会让站点时间线整体错乱
- **标签管理**：列出所有标签及其使用数量，改名即批量改写；改成已有名称等于合并，同一篇里的重复标签会自动去掉
- 新建内容自动生成 Butterfly 规范的 front-matter
- **保存时不破坏你自己加的字段**：内部记住每个键的原始行块，只替换 `title/date/updated/tags/categories/top/comments`，`cover`、`description` 等原样保留
- 兼容四种写法：多行列表、行内 `[a, b]`、单值标量 `categories: 未分类`、数字置顶 `top: 2`
- 左侧编辑、右侧实时预览（自写 Markdown → FlowDocument 渲染器，支持标题、代码块、行内代码、列表、引用、链接、图片）
- 图片可以直接拖进来，也可以**截图后 `Ctrl+V` 粘贴**，都会转存到 `source/images/yyyy/MM/` 并插入链接
- 编辑器底部常驻**字数与预计阅读时长**
- 删除走 **Windows 回收站**，不是直接抹掉
- **保存前自动留一份原文**：存在博客根目录的 `.hexo-manager/backups/posts/`，每篇保留最近 10 份，编辑器里点「历史版本」可回退，恢复前也会先把当前内容备份一次

![编辑器](docs/screenshots/03-editor.png)

### 3. 说说（碎碎念）管理
- 直接编辑 `source/_data/shuoshuo.yml`，不用手动对着 YAML 数组数缩进
- 列表按时间倒序展示内容摘要、标签、作者，支持按内容 / 标签 / 作者搜索
- 新建与编辑用同一套表单：时间、作者、头像、标签、正文，右侧实时预览 Markdown 效果
- 正文支持 **Markdown 与 HTML**（`<img>`、站内链接都行），与站点上的渲染结果一致
- 保留你手写的注释头与自定义字段（`source`、`layout` 等），保存不会把它们洗掉
- 每次写入前自动备份整个数据文件到 `.hexo-manager/backups/shuoshuo/`，最多保留 10 份
- 数据文件不存在时给明确引导，点「新建说说」会自动创建 `source/_data/shuoshuo.yml`

> 对应页面 `source/shuoshuo/index.md` 需要 `type: shuoshuo`，由主题的 `includes/page/shuoshuo.pug` 渲染。

### 4. Hexo 命令控制台
![命令控制台](docs/screenshots/04-console.png)

- 一键 `hexo clean` / `generate` / `server` / `deploy`
- 流式日志 + 彩色分级，并把 Hexo 自带的 ANSI 颜色码还原成真正的颜色
- `hexo server` 自动提取预览地址，点一下就能打开浏览器；「停止」会连 node 子进程一起杀掉，不留僵尸进程
- 命令失败给出针对性中文排查清单
- **能识别「退出码 0 但其实失败了」**：Hexo 在 deployer 缺失时打 ERROR 却仍返回 0，只看退出码会误报成功

### 5. Butterfly 配置管理
- **打开页面自动识别已有配置**：主配置、`_config.production.yml` 之类的环境覆盖配置、主题三处候选位置（根目录覆盖层 / `themes` / `node_modules`）都会找一遍，按 Hexo 的真实优先级合并后填入表单
- 每个字段都能看到「值来自哪个文件第几行」；配置缺失、写坏（Tab 缩进、缺冒号、重复键、引号没闭合）、编码是 GBK 都能读，读不到就用默认值，绝不因为读失败让页面打不开
- 「重新识别」会保留你改过但没保存的内容；从主题默认值继承来的项，保存时不会主动写进你的配置文件
- 可视化编辑 `_config.yml`（站点标题/副标题/描述/作者/关键词/语言/地址）
- 可视化编辑 Butterfly 主题配置（导航菜单逐行编辑、导航栏开关、页脚文字与开关、评论系统）
- 评论系统支持切到 **giscus**，参数（repo / repo_id / category_id）在界面里填，缺失的配置段会自动创建；遇到 Valine / Waline 等其他系统会标成「保持原样」，保存不会把它抹掉
- 采用「点路径 + 行级改写」而不是「解析 → 序列化」，注释、字段顺序、缩进一个字节都不动
- 保存前自动备份为 `_config.yml.yyyyMMdd-HHmmss.bak`，最多保留 10 份
- 「历史备份」里可以查看两个配置文件的全部备份并一键还原；还原前会先备份当前文件，还原后自动重新加载表单
- 离开配置页时如果有未保存的修改，先确认再切走

![配置自动识别](docs/screenshots/07-config.png)

### 6. 一键发布到 GitHub Pages
![发布](docs/screenshots/06-publish-done.png)

- 填 `用户名/仓库名`（也支持直接粘仓库 URL 或 SSH 地址）和 Personal Access Token
- 「检测仓库」先验 Token、看仓库存不存在（不存在可以顺手创建）、Pages 开没开
- **发布前给出内容变更摘要**：新增 / 修改 / 删除各几篇，删除的会逐条列出文件名并单独确认，默认按钮停在「不发布」——误删一篇文章不会因为手快回车就推上线
- 「一键发布」：`hexo clean` → `hexo generate` → 同步到 `.deploy_git` → 提交 → 强制推送 → 调 API 打开 Pages → 给出访问地址
- **不需要装 `hexo-deployer-git`**，也不动你的 `_config.yml`
- 支持**自定义域名**：填了域名会自动写入部署目录根目录的 `CNAME`，并提示还需要在域名服务商处配哪条解析
- Token 用 Windows DPAPI（当前用户作用域）加密后存盘，`settings.json` 被拷走也解不开，日志里全部脱敏
- 内容没变化时重复发布不会报错

### 7. 主题功能（Butterfly）
![主题功能](docs/screenshots/08-features.png)

把 `_config.butterfly.yml` 里能开关的功能集中到一页，不用在 1000 多行 YAML 里翻找 `enable: true`。

- 按「阅读体验 / 外观与动效 / 侧栏卡片 / 评论与互动 / 性能与加速 / 扩展集成 / 搜索引擎优化」七组排列，共 54 项
- 每项都写明它在页面上呈现什么、关掉之后会失去什么
- 有依赖关系的自动联动：关掉「侧栏」，下面的作者卡、标签卡、归档卡等立刻置灰，并说明「需要先启用侧栏」
- 评论系统、站内搜索、数学公式是枚举型，用下拉框选择，选「不使用」即为关闭
- 改动先留在界面，点「保存更改」才写回配置文件；保存前自动备份，并把备份路径告诉你
- 写回是**行级替换**：注释、空行、字段顺序、缩进全部原样保留
- 配置文件里没有的键，保存时按正确缩进补出来，并在卡片上标记「配置中无此项」
- 校验不通过会拦下保存：把出错的卡片描红、滚动过去，并说明具体原因（例如父功能没开却单独打开了子项）
- 配置文件路径显示在页面顶部，一眼能确认改的是哪个文件

> 改完需要重新生成或发布才在线上生效；本地跑着 `hexo server` 的话会自动重载。

### 8. 快捷键

| 按键 | 作用 |
|---|---|
| `Ctrl+S` | 保存（不关窗） |
| `Ctrl+Enter` | 保存并关闭 |
| `Esc` | 关闭编辑器（有未保存修改会先确认） |
| `Ctrl+V` | 剪贴板是图片时转存并插入链接 |
| `Ctrl+1` ~ `Ctrl+7` | 切换左侧七个页面（站点 / 内容 / 说说 / 控制台 / 配置 / 发布 / 主题功能） |
| `Ctrl+F` | 定位到搜索框 |
| `Ctrl+N` | 新建当前类型的内容 |
| `F5` | 重新扫描列表 |

## 运行要求

| 项目 | 说明 |
|---|---|
| 系统 | Windows 10 / 11（仅 Windows） |
| 运行时 | 发行版是自包含单文件 exe，**不需要装 .NET**；从源码构建需要 .NET 10 SDK |
| Hexo | 本机已装 Node.js 与 hexo-cli（工具直接调用 `hexo` 命令） |
| Git | 使用发布功能需要 Git for Windows |

## 下载使用

到 [Releases](../../releases) 下载 `HexoBlogManager-v1.3.0-win-x64.zip`，解压后双击 `HexoBlogManager.exe`。

首次启动先在「站点与目录」里选择你的 Hexo 博客根目录，其余页面会自动跟上。

## 从源码构建

```bash
git clone https://github.com/tianqi-studio/hexo-blog-manager.git
cd hexo-blog-manager/HexoBlogManager
dotnet run
```

发布单文件版本：

```bash
dotnet publish -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## 项目结构

```
HexoBlogManager/
├─ Models/            AppSettings、BlogProfile、BlogSiteInfo、PostMeta、PostKind、
│                     GitHubPublishSettings、BatchEditRequest、TagUsage、ShuoshuoItem、
│                     ThemeFeature、ThemeFeatureRow
├─ Services/
│   ├─ ProcessRunner.cs        一次性执行命令（UTF-8、超时、杀进程树）
│   ├─ HexoCommandRunner.cs    流式执行 hexo 命令
│   ├─ StreamingProcess.cs     可注入分级规则的流式进程（git 用）
│   ├─ AnsiText.cs             ANSI 转义码 → WPF 颜色
│   ├─ BlogSiteService.cs      目录校验 + 站点信息
│   ├─ PostService.cs          三类内容的扫描 / 新建 / 保存 / 发布草稿 / 图片转存
│   ├─ FrontMatter.cs          front-matter 解析与保真重建
│   ├─ MarkdownRenderer.cs     Markdown → FlowDocument
│   ├─ RecycleBin.cs           删除到回收站（SHFileOperation）
│   ├─ PostBackupService.cs    内容历史备份与回退
│   ├─ LogService.cs           运行日志（异常与启动记录落盘）
│   ├─ YamlPathEditor.cs       点路径行级读写 YAML（写入）
│   ├─ YamlFlatReader.cs       容错型 YAML 扁平解析（读取，坏行只警告不中断）
│   ├─ BlogConfigScanner.cs    配置文件自动检测 / 优先级合并 / 字段来源追踪
│   ├─ ConfigService.cs        配置文件定位 / 备份 / 备份列表与还原
│   ├─ DeploymentManifest.cs   发布清单，用于算发布前的变更摘要
│   ├─ ShuoshuoService.cs      说说数据读写（自写 YAML 数组解析，带备份）
│   ├─ SecretProtector.cs      DPAPI 加解密 Token
│   ├─ GitHubApi.cs            GitHub REST API（仓库 / Pages）
│   ├─ GitHubPublisher.cs      一键发布主流程
│   ├─ UpdateChecker.cs        版本更新检查（匿名只读，失败静默）
│   ├─ ThemeFeatureCatalog.cs  Butterfly 功能清单：54 项的路径、默认值、依赖与说明
│   ├─ ThemeFeatureService.cs  主题功能读写：行级改写、依赖校验、保存前备份
│   └─ SettingsService.cs      多档案持久化（%AppData%）
├─ Views/             SiteView、PostsView、PostEditorWindow、PostHistoryWindow、
│                     ShuoshuoView、ShuoshuoEditorWindow、BatchEditWindow、
│                     TagManagerWindow、ConsoleView、ConfigView、
│                     ConfigHistoryWindow、PublishView、FeaturesView、PromptWindow
└─ Styles/Theme.xaml  全局配色与控件样式
_selftest/            回归测试（链接主项目源文件，不需要 WPF）
```

## 几个关键设计取舍

**为什么发布不用 `hexo-deployer-git`？**
它要改你的 `_config.yml` 还要装 npm 包，配错一步整个博客生成都会报错；出错只有一行 git 报错；而且它不负责「帮你把 Pages 打开」。自己用 git 命令行做，每一步都能打日志、都能给中文提示。

**为什么部署目录是 `.deploy_git` 而不是 `public`？**
踩过坑：把 `.git` 放在 `public` 里，git 的对象文件是只读的，`hexo clean` 想删 `public` 时会报 `ENOENT`，「清理缓存」从此永久失败。换成博客根目录的独立目录后，clean 不受影响，提交历史还是增量的。这个名字也和 `hexo-deployer-git` 保持一致。

**为什么 Token 用 DPAPI？**
`%AppData%` 下的文件任何程序都读得到，明文存等于把仓库写权限送人。DPAPI 的密钥由 Windows 按当前用户托管，程序里不存任何密钥。

**为什么 YAML 用行级改写而不是解析再序列化？**
用户的配置文件里有大量注释、空行、特殊缩进。解析再写回会把这些全部洗掉，改一个标题却毁掉整份配置，这是不可接受的。

**为什么发布摘要按源文件算，而不是按生成的 html 数？**
用户关心的是「这次是不是少了一篇文章」。「public 里多了 37 个文件」是生成器的中间产物，看不出任何问题。清单记在 `.hexo-manager/last-publish.json`，用「路径 + 长度 + 修改时间」比对，上千篇也不用逐个算哈希。

## 自检

`_selftest` 是一个控制台工程，直接链接主项目的纯逻辑源文件（不依赖 WPF），覆盖 front-matter 解析与保真重建、YAML 行级编辑、备份与还原、草稿发布、发布变更摘要、说说 YAML 解析与往返、主题功能读取 / 校验 / 保注释写入、DPAPI 往返、GitHub API（对着本地 mock 服务）、以及真实的 `hexo generate` + git 推送流程。

```bash
cd _selftest
dotnet run
# ===== 合计：通过 365 项，失败 0 项 =====
```

> 自检会用到 `D:\testblog` 这个本地测试博客（Hexo 8 + Butterfly 5.7.2），路径写在 `_selftest/Program.cs` 顶部，可以改成你自己的。

## 已知限制

1. Markdown 预览是「看结构」级别，不渲染表格、数学公式、嵌套 HTML
2. 编辑已有内容不能改文件名（避免站内链接和外部收录失效）
3. 拖入或粘贴的图片固定进 `source/images/`，没有跟 `post_asset_folder` 联动
4. 发布走分支模式（`gh-pages`），没有生成 GitHub Actions 工作流
5. 标签重命名只作用于当前列表范围：在「文章」里改名，草稿里的同名标签不会跟着变
6. 没有批量导入 / 导出 Markdown 的入口
7. 更新检查只提示新版本并给出下载页，不会自动下载替换
8. 自定义域名只负责写 `CNAME` 文件，DNS 解析与 Enforce HTTPS 仍需到域名服务商和仓库设置里完成
9. 主题功能只覆盖 `_config.butterfly.yml` 里的开关；`_config.yml`、`inject` 自定义代码、主题源码改动都不在这个页面
10. 主题功能不做「一键还原默认」，因为不同 Butterfly 版本的默认值不一样，猜错会改坏配置；需要回退时用「配置管理 → 历史备份」

## 说明

测试站为 Hexo 8.1.2 + Butterfly 5.7.2，界面截图都是程序真实渲染后截的，不是设计稿。

## 许可证

本项目采用 [MIT License](LICENSE) 开源。

你可以自由使用、修改、分发，包括商用，只需保留版权声明与许可声明。软件按「现状」提供，不附带任何担保。
