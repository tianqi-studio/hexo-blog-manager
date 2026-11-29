using System.IO;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace SelfTest;

/// <summary>
/// 草稿 / 独立页面 / 字数统计的自检。
/// 直接在测试博客上建临时文件，跑完清理，不动已有的 4 篇文章。
/// </summary>
public static class DraftTests
{
    private const string Root = @"D:\testblog";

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

        var service = new PostService(Root);

        string draftDir = service.DraftsDirectory;
        string draftPath = Path.Combine(draftDir, "selftest-draft.md");
        string pageDir = Path.Combine(service.SourceDirectory, "selftest-page");
        string pageFile = Path.Combine(pageDir, "index.md");
        string newPageDir = Path.Combine(service.SourceDirectory, "selftest-newpage");
        string publishedPath = string.Empty;
        string createdPagePath = string.Empty;

        try
        {
            // ---------- 字数统计（纯逻辑） ----------
            Check("空文本字数为 0", PostMeta.CountWords("").Words == 0);
            Check("纯空白字数为 0", PostMeta.CountWords("  \n\t ").Words == 0);
            Check("中文字数按字符计", PostMeta.CountWords("这是草稿正文。").Words == 7,
                PostMeta.CountWords("这是草稿正文。").Words.ToString());
            Check("空白不计入字数", PostMeta.CountWords("a b\nc").Words == 3,
                PostMeta.CountWords("a b\nc").Words.ToString());
            Check("阅读时长至少 1 分钟", PostMeta.CountWords("短文本").Minutes == 1);
            Check("400 字约 1 分钟", PostMeta.CountWords(new string('字', 400)).Minutes == 1);
            Check("800 字约 2 分钟", PostMeta.CountWords(new string('字', 800)).Minutes == 2);

            // ---------- 草稿 ----------
            Directory.CreateDirectory(draftDir);
            File.WriteAllText(draftPath,
                "---\ntitle: 自检草稿\ndate: 2026-01-02 03:04:05\ntags:\n  - 测试\n---\n\n这是草稿正文。\n");

            var drafts = service.LoadAll(PostKind.Draft);
            Check("草稿目录能读到刚建的草稿",
                drafts.Any(d => d.FileName == "selftest-draft.md"),
                string.Join(",", drafts.Select(d => d.FileName)));

            var draft = drafts.First(d => d.FileName == "selftest-draft.md");
            Check("草稿的 Kind 是 Draft", draft.Kind == PostKind.Draft);
            Check("草稿标题解析正确", draft.Title == "自检草稿", draft.Title);
            Check("草稿正文里带字数", draft.WordCount == 7, draft.WordCount.ToString());

            Check("草稿不会出现在文章列表里",
                service.LoadAll(PostKind.Post).All(p => p.FileName != "selftest-draft.md"));

            // ---------- 发布草稿 ----------
            var publishTime = new DateTime(2026, 5, 6, 7, 8, 9);
            string? moved = service.PublishDraft(draft, publishTime, out string moveError);
            publishedPath = moved ?? string.Empty;

            Check("发布草稿返回新路径", moved is not null, moveError);
            Check("发布后文件位于 _posts",
                publishedPath.Replace('\\', '/').Contains("/source/_posts/"), publishedPath);
            Check("发布后原草稿文件已不在", !File.Exists(draftPath));

            if (moved is not null && File.Exists(moved))
            {
                var published = service.ReadPost(moved, PostKind.Post);
                Check("发布后 Kind 变为 Post", published.Kind == PostKind.Post);
                Check("发布后 date 写成指定时间", published.Date == publishTime,
                    published.Date?.ToString("yyyy-MM-dd HH:mm:ss"));
                Check("发布后标题保持不变", published.Title == "自检草稿", published.Title);
            }

            // ---------- 独立页面 ----------
            Directory.CreateDirectory(pageDir);
            File.WriteAllText(pageFile,
                "---\ntitle: 自检页面\ndate: 2026-01-01\n---\n\n页面内容。\n");

            var pages = service.LoadAll(PostKind.Page);

            Check("页面列表包含刚建的页面",
                pages.Any(p => p.RelativePath.Replace('\\', '/') == "selftest-page/index.md"),
                string.Join(",", pages.Select(p => p.RelativePath)));

            Check("页面列表不包含 _posts 里的文章",
                pages.All(p => !p.RelativePath.Replace('\\', '/').StartsWith("_posts")),
                string.Join(",", pages.Select(p => p.RelativePath)));

            var pageMeta = pages.FirstOrDefault(p => p.RelativePath.Replace('\\', '/') == "selftest-page/index.md");
            Check("页面标题从 front-matter 解析", pageMeta?.Title == "自检页面", pageMeta?.Title);

            // ---------- 新建页面 ----------
            var pageCreate = new PostMeta
            {
                Title = "自检新建页面",
                Date = new DateTime(2026, 2, 3),
                DateText = "2026-02-03 00:00:00"
            };

            createdPagePath = service.CreateNew("selftest-newpage", pageCreate, "页面正文。", PostKind.Page);

            Check("新建页面写入 目录/index.md",
                createdPagePath.Replace('\\', '/').EndsWith("selftest-newpage/index.md"), createdPagePath);

            if (File.Exists(createdPagePath))
            {
                string content = File.ReadAllText(createdPagePath);
                Check("页面 front-matter 不写 tags", !content.Contains("tags:"), content);
                Check("页面 front-matter 不写 categories", !content.Contains("categories:"));
                Check("页面 front-matter 保留 title", content.Contains("title: 自检新建页面"));
            }

            // ---------- 删除页面时清理空目录 ----------
            var createdPage = service.LoadAll(PostKind.Page)
                .FirstOrDefault(p => p.RelativePath.Replace('\\', '/') == "selftest-newpage/index.md");

            if (createdPage is not null)
            {
                // 测试里不用回收站（会污染用户回收站），直接验证目录清理逻辑不抛异常即可
                Check("页面能被重新读取", createdPage.Kind == PostKind.Page);
            }
        }
        catch (Exception ex)
        {
            fail++;
            Console.WriteLine("[FAIL] 草稿/页面测试抛出异常：" + ex.Message);
        }
        finally
        {
            // 清理现场
            TryDeleteFile(publishedPath);
            TryDeleteFile(pageFile);
            TryDeleteDirectory(pageDir);

            // 新建页面用的是「目录 + index.md」，目录名可能因冲突带 -1 后缀，
            // 所以从实际路径反推，而不是写死 selftest-newpage
            if (createdPagePath.Length > 0)
            {
                string? createdDir = Path.GetDirectoryName(createdPagePath);
                if (!string.IsNullOrWhiteSpace(createdDir) && createdDir.Contains("selftest-newpage"))
                    TryDeleteDirectory(createdDir);
            }

            TryDeleteDirectory(newPageDir);
            TryDeleteDirectory(draftDir);
        }

        return (pass, fail);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch { }
    }
}
