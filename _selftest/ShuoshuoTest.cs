using System.IO;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace SelfTest;

/// <summary>
/// 说说数据读写的自检。
/// 覆盖：真实文件格式、块标量、行内数组、引号、注释头、未知字段保留、
/// 序列化往返、排序、备份、摘要清洗。
/// </summary>
public static class ShuoshuoTests
{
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

        // ---------- 1. 用户博客里的真实格式 ----------
        const string sample = """
            # 碎碎念数据
            # 每条格式：author、avatar、date、content、tags
            - author: ximou
              avatar: /img/avatar.jpg
              date: 2026-11-27 21:30:00
              content: 碎碎念开张，先占个位。以后一些短内容就放这里。
              tags:
                - 碎碎念
            """;

        var warnings = new List<string>();
        var items = ShuoshuoService.Parse(sample, warnings, out var header);

        Check("解析出 1 条说说", items.Count == 1, items.Count.ToString());
        Check("author 解析正确", items[0].Author == "ximou", items[0].Author);
        Check("avatar 解析正确", items[0].Avatar == "/img/avatar.jpg", items[0].Avatar);
        Check("content 解析正确",
            items[0].Content == "碎碎念开张，先占个位。以后一些短内容就放这里。", items[0].Content);
        Check("tags 解析为 1 个", items[0].Tags.Count == 1, items[0].Tags.Count.ToString());
        Check("tags 值正确", items[0].Tags[0] == "碎碎念", items[0].Tags[0]);
        Check("date 解析为 2026-11-27 21:30",
            items[0].Date == new DateTime(2026, 11, 27, 21, 30, 0), items[0].Date.ToString("yyyy-MM-dd HH:mm:ss"));
        Check("注释头被保留（2 行）", header.Count == 2, header.Count.ToString());
        Check("正常文件没有警告", warnings.Count == 0, string.Join(";", warnings));

        // ---------- 2. 块标量 + 行内数组 + 多条 ----------
        const string multi = """
            - author: a
              date: 2026-12-01 10:00:00
              content: |-
                第一行
                第二行
              tags: [标签一, 标签二]
            - author: b
              date: 2026-11-01 09:00:00
              content: 单行内容
            """;

        var multiItems = ShuoshuoService.Parse(multi, new List<string>(), out _);

        Check("多条解析出 2 条", multiItems.Count == 2, multiItems.Count.ToString());
        Check("块标量保留换行",
            multiItems[0].Content == "第一行\n第二行",
            multiItems[0].Content.Replace("\n", "\\n"));
        Check("行内数组解析出 2 个标签", multiItems[0].Tags.Count == 2, multiItems[0].Tags.Count.ToString());
        Check("第二条没有标签", multiItems[1].Tags.Count == 0);
        Check("第二条内容正确", multiItems[1].Content == "单行内容", multiItems[1].Content);

        // ---------- 3. 引号与特殊字符 ----------
        const string quoted = """
            - content: "带: 冒号的内容"
              date: 2026-01-01 00:00:00
            - content: 'it''s fine'
              date: 2026-01-02 00:00:00
            """;

        var quotedItems = ShuoshuoService.Parse(quoted, new List<string>(), out _);

        Check("双引号里的冒号不被当成结构", quotedItems[0].Content == "带: 冒号的内容", quotedItems[0].Content);
        Check("单引号转义（'' → '）", quotedItems[1].Content == "it's fine", quotedItems[1].Content);

        // ---------- 4. 未知字段保留 ----------
        const string withExtra = """
            - content: 带扩展字段
              date: 2026-02-02 08:00:00
              source: custom.md
              layout: moment
            """;

        var extraItems = ShuoshuoService.Parse(withExtra, new List<string>(), out _);

        Check("未知字段收进 Extra", extraItems[0].Extra.Count == 2, extraItems[0].Extra.Count.ToString());
        Check("source 字段值正确",
            extraItems[0].Extra.TryGetValue("source", out var src) && src == "custom.md");

        string extraText = ShuoshuoService.Serialize(extraItems, null);
        Check("未知字段被写回", extraText.Contains("source: custom.md"), extraText);
        Check("未知字段被写回（layout）", extraText.Contains("layout: moment"));

        // ---------- 5. 序列化 → 再解析 往返一致 ----------
        var original = new List<ShuoshuoItem>
        {
            new()
            {
                Author = "ximou",
                Avatar = "/img/avatar.jpg",
                Date = new DateTime(2026, 12, 5, 16, 30, 0),
                Content = "第一行\n第二行带: 冒号和 # 井号",
                Tags = new List<string> { "日常", "技术" }
            },
            new()
            {
                Date = new DateTime(2026, 12, 1, 9, 0, 0),
                Content = "单行内容，含 <img src=\"/img/a.png\"> 标签",
                Tags = new List<string>()
            }
        };

        string serialized = ShuoshuoService.Serialize(original, null);
        var roundTrip = ShuoshuoService.Parse(serialized, new List<string>(), out _);

        Check("往返后条数一致", roundTrip.Count == 2, roundTrip.Count.ToString());
        Check("往返后多行内容一致",
            roundTrip[0].Content == original[0].Content,
            roundTrip[0].Content.Replace("\n", "\\n"));
        Check("往返后标签一致",
            roundTrip[0].Tags.Count == 2 && roundTrip[0].Tags[1] == "技术",
            string.Join(",", roundTrip[0].Tags));
        Check("往返后含 HTML 的内容一致",
            roundTrip[1].Content == original[1].Content, roundTrip[1].Content);
        Check("往返后时间一致",
            roundTrip[0].Date == original[0].Date, roundTrip[0].Date.ToString("yyyy-MM-dd HH:mm:ss"));
        Check("空标签写成 []", serialized.Contains("tags: []"), serialized);
        Check("多行内容使用块标量", serialized.Contains("content: |-"), serialized);

        // ---------- 6. 空输入 ----------
        var empty = ShuoshuoService.Parse(string.Empty, new List<string>(), out var emptyHeader);
        Check("空文件解析为 0 条", empty.Count == 0);
        Check("空文件没有注释头", emptyHeader.Count == 0);

        var commentOnly = ShuoshuoService.Parse("# 只有注释\n# 第二行", new List<string>(), out var commentHeader);
        Check("只有注释时 0 条", commentOnly.Count == 0);
        Check("只有注释时保留注释头", commentHeader.Count == 2, commentHeader.Count.ToString());

        // ---------- 7. 缺少日期 ----------
        var noDateWarnings = new List<string>();
        var noDate = ShuoshuoService.Parse("- content: 没有日期", noDateWarnings, out _);

        Check("缺日期仍能解析", noDate.Count == 1);
        Check("缺日期补当前时间", noDate[0].Date != default);
        Check("缺日期给出警告", noDateWarnings.Count > 0, string.Join(";", noDateWarnings));

        // ---------- 8. 摘要清洗 ----------
        var summaryItem = new ShuoshuoItem
        {
            Content = "## 标题\n\n![图](/img/a.png) 正文 <b>加粗</b> [链接](https://x.com)"
        };

        string summary = summaryItem.Summary;
        Check("摘要不含 Markdown 标题符号", !summary.Contains("##"), summary);
        Check("摘要里图片变成占位", summary.Contains("[图片]"), summary);
        Check("摘要不含 HTML 标签", !summary.Contains("<b>"), summary);
        Check("摘要保留链接文字", summary.Contains("链接"), summary);

        // ---------- 9. 真实读写：排序与备份 ----------
        string tempRoot = Path.Combine(Path.GetTempPath(), "hexo-manager-shuoshuo-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            var service = new ShuoshuoService(tempRoot);

            Check("初始状态没有数据文件", !service.Exists);

            var unordered = new List<ShuoshuoItem>
            {
                new() { Date = new DateTime(2026, 1, 1), Content = "早的" },
                new() { Date = new DateTime(2026, 3, 1), Content = "晚的" },
                new() { Date = new DateTime(2026, 2, 1), Content = "中间的" }
            };

            service.Save(unordered);

            Check("保存后文件已创建", File.Exists(service.DataFilePath));
            Check("保存时自动创建 _data 目录", Directory.Exists(service.DataDirectory));

            var loaded = service.Load(out var loadWarnings);

            Check("读回 3 条", loaded.Count == 3, loaded.Count.ToString());
            Check("读回按时间倒序",
                loaded[0].Content == "晚的" && loaded[2].Content == "早的",
                string.Join(",", loaded.Select(i => i.Content)));
            Check("读回没有警告", loadWarnings.Count == 0, string.Join(";", loadWarnings));

            // 第二次保存应产生备份
            service.Save(loaded);

            int backups = Directory.Exists(service.BackupDirectory)
                ? Directory.GetFiles(service.BackupDirectory, "shuoshuo-*.yml").Length
                : 0;

            Check("第二次保存生成了备份", backups >= 1, backups.ToString());
            Check("备份目录自带 .gitignore",
                File.Exists(Path.Combine(tempRoot, ".hexo-manager", ".gitignore")));

            // 备份数量上限
            for (int i = 0; i < 12; i++)
                service.Save(loaded);

            int capped = Directory.GetFiles(service.BackupDirectory, "shuoshuo-*.yml").Length;
            Check("备份数量不超过 10 份", capped <= 10, capped.ToString());
        }
        catch (Exception ex)
        {
            fail++;
            Console.WriteLine("[FAIL] 说说读写测试抛出异常：" + ex.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch { }
        }

        return (pass, fail);
    }
}
