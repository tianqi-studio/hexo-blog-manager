using System.IO;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace SelfTest;

/// <summary>
/// Butterfly 主题功能模块的自检。
///
/// 覆盖四类风险：
/// 1) 写错 YAML 键或值 —— 主题不认，静默失效，比报错更难查；
/// 2) 破坏配置文件 —— 注释被洗掉、无关行被改写；
/// 3) 依赖关系失守 —— 父功能关着却把子功能写进配置；
/// 4) 往返不一致 —— 保存后读回来和界面上显示的不一样。
///
/// 全部操作在临时目录里的模拟配置上进行，不碰用户的真实博客。
/// </summary>
public static class ThemeFeatureTests
{
    /// <summary>一份贴近真实结构的主题配置，带注释与分组空行。</summary>
    private const string SampleConfig = """
# --------------------------------------
# 这是顶部说明注释，任何操作都不能删掉它
# --------------------------------------

nav:
  logo: /img/logo.png

toc:
  post: true
  page: false
  number: true
  expand: true
  style_simple: false
  scroll_percent: true

wordcount:
  enable: true
  post_wordcount: true
  min2read: true
  total_wordcount: true

aside:
  enable: true
  card_author:
    enable: true
  card_tags:
    enable: true

comments:
  use: Giscus
  lazyload: false
  count: false

giscus:
  repo: someone/blog
  repo_id: R_abc
  category_id: D_abc

search:
  use: local_search

math:
  use: mathjax

darkmode:
  enable: yes
  button: true

copy:
  enable: true
  copyright:
    enable: false

preloader:
  enable: false
""";

    public static (int Pass, int Fail) Run()
    {
        int pass = 0, fail = 0;

        void Check(string name, bool ok, string? detail = null)
        {
            if (ok)
            {
                pass++;
                Console.WriteLine($"[PASS] {name}");
            }
            else
            {
                fail++;
                Console.WriteLine($"[FAIL] {name}" + (detail is null ? "" : $"  → 实际：{detail}"));
            }
        }

        string root = Path.Combine(Path.GetTempPath(), "hexo-selftest-theme");
        string configPath = Path.Combine(root, "_config.butterfly.yml");

        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            Directory.CreateDirectory(root);
            File.WriteAllText(configPath, SampleConfig);

            var service = new ThemeFeatureService(root);

            // ==========================================================
            // 1. 定义完整性
            // ==========================================================
            var all = ThemeFeatureCatalog.All;

            Check("功能清单不为空", all.Count > 20, all.Count.ToString());
            Check("Id 无重复",
                all.Select(f => f.Id).Distinct(StringComparer.Ordinal).Count() == all.Count);
            Check("Id 与 YAML 路径一致", all.All(f => f.Id == f.YamlPath));
            Check("每项都有名称与说明",
                all.All(f => f.Name.Length > 0 && f.Description.Length > 0));
            Check("开关型都有默认值",
                all.Where(f => f.Kind == ThemeFeatureKind.Switch)
                   .All(f => f.DefaultValue is "true" or "false"));
            Check("枚举型至少两个候选（含不使用）",
                all.Where(f => f.Kind == ThemeFeatureKind.Choice).All(f => f.Choices.Count >= 2));
            Check("枚举型的默认值都在候选里",
                all.Where(f => f.Kind == ThemeFeatureKind.Choice)
                   .All(f => f.Choices.Any(c => c.Value == f.DefaultValue)));
            Check("依赖指向的功能都存在",
                all.Where(f => f.DependsOn.Length > 0)
                   .All(f => ThemeFeatureCatalog.Find(f.DependsOn) is not null));
            Check("依赖不指向自身", all.All(f => f.DependsOn != f.Id));

            // ==========================================================
            // 2. 定位与读取
            // ==========================================================
            Check("能在博客根目录找到配置文件", service.ConfigExists, service.ConfigPath ?? "null");

            var load = service.Load();
            Check("读取成功", load.Success, load.Message);
            Check("读到 toc.post = true", load.Values["toc.post"] == "true", load.Values["toc.post"]);
            Check("读到 toc.page = false", load.Values["toc.page"] == "false", load.Values["toc.page"]);
            Check("读到 preloader = false", load.Values["preloader.enable"] == "false");
            Check("读到 comments.use = Giscus", load.Values["comments.use"] == "Giscus", load.Values["comments.use"]);
            Check("读到 search.use = local_search", load.Values["search.use"] == "local_search");

            // YAML 的 yes 应被归一成 true，否则界面会显示成关闭
            Check("布尔写法 yes 归一为 true", load.Values["darkmode.enable"] == "true", load.Values["darkmode.enable"]);

            // 文件里没有的键：用默认值，并记入缺失列表
            Check("缺失的键用默认值（pjax 默认关）",
                load.Values["pjax.enable"] == "false", load.Values["pjax.enable"]);
            Check("缺失的键被记入 MissingPaths",
                load.MissingPaths.Contains("pjax.enable"));
            Check("缺失的枚举键用默认值（math 默认 mathjax）",
                load.Values["math.use"] == "mathjax", load.Values["math.use"]);

            // ==========================================================
            // 3. 校验
            // ==========================================================
            var baseValues = new Dictionary<string, string>(load.Values, StringComparer.Ordinal);

            Dictionary<string, string> Clone() => new(baseValues, StringComparer.Ordinal);

            var bad1 = Clone();
            bad1["comments.use"] = "NotARealSystem";
            var v1 = ThemeFeatureService.Validate(bad1);
            Check("枚举值不在候选里被判为错误", v1.HasErrors);
            Check("错误定位到对应功能",
                v1.Errors.Count > 0 && v1.Errors[0].FeatureId == "comments.use",
                v1.Errors.Count > 0 ? v1.Errors[0].FeatureId : "无错误");

            var bad2 = Clone();
            bad2["aside.enable"] = "false";
            bad2["aside.card_author.enable"] = "true";
            var v2 = ThemeFeatureService.Validate(bad2);
            Check("父功能关闭时子功能开启被判为错误", v2.HasErrors);
            Check("错误信息点名了父功能",
                v2.Errors.Any(e => e.Message.Contains("侧栏")), 
                v2.Errors.Count > 0 ? v2.Errors[0].Message : "无错误");

            var bad3 = Clone();
            bad3["wordcount.enable"] = "false";
            bad3["wordcount.min2read"] = "true";
            Check("字数子项在总开关关闭时被判为错误",
                ThemeFeatureService.Validate(bad3).HasErrors);

            // 父子一起关是合法状态。这里用 copy 而不是 aside：
            // aside 下面有七八个卡片，只关其中两个仍会触发其余卡片的依赖错误。
            var okValues = Clone();
            okValues["copy.enable"] = "false";
            okValues["copy.copyright.enable"] = "false";
            Check("父子同时关闭可以通过", !ThemeFeatureService.Validate(okValues).HasErrors);

            // Giscus 缺仓库信息：属于「能保存但不会生效」，应当是警告而非错误
            var warnValues = Clone();
            warnValues["comments.use"] = "Giscus";
            var warnResult = ThemeFeatureService.Validate(warnValues);
            Check("Giscus 配置齐全时无警告", warnResult.Warnings.Count == 0);

            // 枚举切到不使用是合法操作
            var noneValues = Clone();
            noneValues["comments.use"] = string.Empty;
            Check("评论系统可切换为不使用", !ThemeFeatureService.Validate(noneValues).HasErrors);

            // ==========================================================
            // 4. 保存：只改点过的行
            // ==========================================================
            var toSave = Clone();
            toSave["preloader.enable"] = "true";
            toSave["toc.page"] = "true";

            var saveResult = service.Save(toSave, load.Values);
            Check("保存成功", saveResult.Success, saveResult.Message);
            Check("报告了实际改动项", saveResult.Changed.Count == 2, saveResult.Changed.Count.ToString());
            Check("生成了备份文件", saveResult.BackupPath is not null && File.Exists(saveResult.BackupPath),
                saveResult.BackupPath ?? "null");

            string after = File.ReadAllText(configPath);
            Check("顶部注释仍在", after.Contains("这是顶部说明注释"));
            Check("分组空行结构未被破坏", after.Contains("nav:\n  logo: /img/logo.png"));
            Check("preloader 已写入 true",
                after.Contains("preloader:\n  enable: true"),
                after.Substring(Math.Max(0, after.IndexOf("preloader:", StringComparison.Ordinal))));
            Check("toc.page 已写入 true", after.Contains("page: true"));

            // 再读一次，确认往返一致
            var reload = service.Load();
            Check("往返：preloader 为 true", reload.Values["preloader.enable"] == "true");
            Check("往返：toc.page 为 true", reload.Values["toc.page"] == "true");
            Check("往返：未改动的 toc.post 仍为 true", reload.Values["toc.post"] == "true");
            Check("往返：未改动的 comments.use 仍为 Giscus",
                reload.Values["comments.use"] == "Giscus");

            // ==========================================================
            // 5. 保存：缺失的键会被补出来
            // ==========================================================
            var addValues = new Dictionary<string, string>(reload.Values, StringComparer.Ordinal);
            addValues["pjax.enable"] = "true";

            var addResult = service.Save(addValues, reload.Values);
            Check("补写缺失键成功", addResult.Success, addResult.Message);

            string afterAdd = File.ReadAllText(configPath);
            Check("pjax 段被新建", afterAdd.Contains("pjax:"));
            Check("新建的 pjax.enable 为 true",
                afterAdd.Contains("pjax:\n  enable: true"),
                afterAdd.Length > 160 ? afterAdd[^120..] : afterAdd);

            var reload2 = service.Load();
            Check("往返：pjax 读回为 true", reload2.Values["pjax.enable"] == "true");
            Check("pjax 不再出现在缺失列表", !reload2.MissingPaths.Contains("pjax.enable"));

            // ==========================================================
            // 6. 保存：没有改动时不写文件
            // ==========================================================
            string beforeNoop = File.ReadAllText(configPath);
            var noop = service.Save(new Dictionary<string, string>(reload2.Values, StringComparer.Ordinal),
                                    reload2.Values);
            Check("无改动时保存不报错", noop.Success);
            Check("无改动时不写入文件", noop.Changed.Count == 0);
            Check("无改动时文件字节不变", File.ReadAllText(configPath) == beforeNoop);

            // ==========================================================
            // 7. 保存：校验失败时不落盘
            // ==========================================================
            string beforeInvalid = File.ReadAllText(configPath);
            var invalid = new Dictionary<string, string>(reload2.Values, StringComparer.Ordinal);
            invalid["aside.enable"] = "false";
            invalid["aside.card_author.enable"] = "true";

            var invalidResult = service.Save(invalid, reload2.Values);
            Check("校验失败时保存被拒绝", !invalidResult.Success);
            Check("校验失败时给出定位信息",
                invalidResult.FeatureId == "aside.card_author.enable", invalidResult.FeatureId ?? "null");
            Check("校验失败时文件未被改动", File.ReadAllText(configPath) == beforeInvalid);

            // ==========================================================
            // 8. 行模型与依赖联动
            // ==========================================================
            var rows = ThemeFeatureRowFactory.Build(reload2.Values, reload2.MissingPaths);
            Check("行模型数量与定义一致", rows.Count == all.Count, $"{rows.Count} vs {all.Count}");

            var asideRow = rows.First(r => r.Definition.Id == "aside.enable");
            var authorRow = rows.First(r => r.Definition.Id == "aside.card_author.enable");

            Check("侧栏默认未被挡住", !authorRow.IsBlocked);

            asideRow.SetOn(false);
            ThemeFeatureRowFactory.ApplyDependencies(rows);
            Check("关闭侧栏后作者卡被挡住", authorRow.IsBlocked);
            Check("被挡住时记录了父功能名", authorRow.BlockedBy == "侧栏", authorRow.BlockedBy);
            Check("被挡住时控件不可交互", !authorRow.IsInteractive);

            asideRow.SetOn(true);
            ThemeFeatureRowFactory.ApplyDependencies(rows);
            Check("重新打开侧栏后作者卡恢复", !authorRow.IsBlocked);

            // 状态文案
            Check("开启态文案为「已启用」", asideRow.StatusText == "已启用", asideRow.StatusText);

            var commentRow = rows.First(r => r.Definition.Id == "comments.use");
            Check("枚举型不是开关", !commentRow.IsSwitch && commentRow.IsChoice);
            Check("枚举型的状态显示选项名", commentRow.StatusText.Contains("Giscus"), commentRow.StatusText);
            Check("枚举型选「不使用」时视为关闭",
                new ThemeFeatureRow(commentRow.Definition, string.Empty, false).IsOn == false);

            // 关闭态才有影响提示
            var impactRow = rows.First(r => r.Definition.Id == "lazyload.enable");
            impactRow.SetOn(false);
            Check("关闭后展示影响提示", impactRow.ShowImpact);
            Check("关闭态文案为「已关闭」", impactRow.StatusText == "已关闭", impactRow.StatusText);
            impactRow.SetOn(true);
            Check("开启后不展示影响提示", !impactRow.ShowImpact);

            // ==========================================================
            // 9. 分组
            // ==========================================================
            var groups = ThemeFeatureRowFactory.Group(rows);
            Check("分组数量为 7", groups.Count == 7, groups.Count.ToString());

            var order = groups.Select(g => g.Group).ToList();
            Check("分组顺序固定",
                order.SequenceEqual(new[]
                {
                    ThemeFeatureGroup.Reading,
                    ThemeFeatureGroup.Visual,
                    ThemeFeatureGroup.Aside,
                    ThemeFeatureGroup.Interaction,
                    ThemeFeatureGroup.Performance,
                    ThemeFeatureGroup.Extension,
                    ThemeFeatureGroup.Seo
                }),
                string.Join(" → ", order));

            Check("分组摘要含已启用计数",
                groups[0].Summary.Contains("已启用"), groups[0].Summary);

            // ==========================================================
            // 10. 找不到配置文件时的行为
            // ==========================================================
            string emptyRoot = Path.Combine(root, "no-config");
            Directory.CreateDirectory(emptyRoot);

            var missingService = new ThemeFeatureService(emptyRoot);
            Check("没有配置文件时 ConfigExists 为 false", !missingService.ConfigExists);

            var missingLoad = missingService.Load();
            Check("没有配置文件时读取返回失败但不抛异常", !missingLoad.Success);
            Check("没有配置文件时仍给出默认值",
                missingLoad.Values.Count == all.Count, missingLoad.Values.Count.ToString());
            Check("没有配置文件时保存被拒绝", !missingService.Save(
                missingLoad.Values, missingLoad.Values).Success);
        }
        catch (Exception ex)
        {
            fail++;
            Console.WriteLine($"[FAIL] 主题功能自检异常中断 → {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch { /* 临时目录删不掉不影响结论 */ }
        }

        return (pass, fail);
    }
}
