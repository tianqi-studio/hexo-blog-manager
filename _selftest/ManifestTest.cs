using System.IO;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace SelfTest;

/// <summary>
/// 发布清单（.hexo-manager/last-publish.json）的自检。
/// 覆盖：首次发布、无变化、新增、修改、删除、草稿不参与。
/// </summary>
public static class ManifestTests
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
        string managerDir = Path.Combine(Root, ".hexo-manager");
        string manifestPath = Path.Combine(managerDir, "last-publish.json");
        string testFile = Path.Combine(service.PostsDirectory, "selftest-manifest.md");
        string draftDir = service.DraftsDirectory;
        string draftFile = Path.Combine(draftDir, "selftest-manifest-draft.md");

        try
        {
            // 从干净状态开始，避免上一次测试残留影响判断
            if (File.Exists(manifestPath))
                File.Delete(manifestPath);

            // ---------- 首次发布 ----------
            var first = DeploymentManifest.Compare(Root);
            Check("没有清单时判定为首次发布", first.IsFirstPublish);
            Check("首次发布统计到内容文件", first.Total >= 4, first.Total.ToString());
            Check("首次发布的描述里带文件数", first.Brief.Contains(first.Total.ToString()), first.Brief);

            // ---------- 写入清单 ----------
            DeploymentManifest.Save(Root);
            Check("清单文件已生成", File.Exists(manifestPath));
            Check("清单目录自带 .gitignore",
                File.Exists(Path.Combine(managerDir, ".gitignore")));

            var unchanged = DeploymentManifest.Compare(Root);
            Check("刚保存后判断为非首次", !unchanged.IsFirstPublish);
            Check("刚保存后没有变化", !unchanged.HasChanges,
                $"新增{unchanged.Added.Count}/修改{unchanged.Modified.Count}/删除{unchanged.Removed.Count}");

            // ---------- 新增 ----------
            File.WriteAllText(testFile, "---\ntitle: 清单测试\n---\n\n内容\n");

            var added = DeploymentManifest.Compare(Root);
            Check("新增文件被识别为新增",
                added.Added.Any(p => p.EndsWith("selftest-manifest.md", StringComparison.Ordinal)),
                string.Join(",", added.Added));
            Check("新增不算修改", added.Modified.All(p => !p.EndsWith("selftest-manifest.md", StringComparison.Ordinal)));

            // ---------- 修改 ----------
            // 先把「新增」这一刻存成基线，否则改这个文件仍然只会被当成「新增」
            DeploymentManifest.Save(Root);

            File.WriteAllText(testFile, "---\ntitle: 清单测试\n---\n\n内容变得不一样了。\n");
            File.SetLastWriteTimeUtc(testFile, DateTime.UtcNow.AddMinutes(2));

            var modified = DeploymentManifest.Compare(Root);
            Check("改过的文件被识别为修改",
                modified.Modified.Any(p => p.EndsWith("selftest-manifest.md", StringComparison.Ordinal)),
                string.Join(",", modified.Modified));

            // ---------- 删除 ----------
            File.Delete(testFile);

            var removed = DeploymentManifest.Compare(Root);
            Check("删除的文件被识别为删除",
                removed.Removed.Any(p => p.EndsWith("selftest-manifest.md", StringComparison.Ordinal)),
                string.Join(",", removed.Removed));

            string describe = removed.Describe();
            Check("删除时摘要里详细列出路径", describe.Contains("selftest-manifest.md"), describe);
            Check("删除时给出误删提示", describe.Contains("误删"), describe);

            // ---------- 草稿不参与发布摘要 ----------
            Directory.CreateDirectory(draftDir);
            File.WriteAllText(draftFile, "---\ntitle: 草稿不该出现\n---\n\n草稿\n");

            var withDraft = DeploymentManifest.Compare(Root);
            Check("草稿不影响发布摘要",
                withDraft.Added.All(p => !p.Contains("selftest-manifest-draft")),
                string.Join(",", withDraft.Added));

            // ---------- 摘要文案 ----------
            Check("无变化时描述不报错", !unchanged.HasChanges && unchanged.Describe().Contains("完全一致"));
        }
        catch (Exception ex)
        {
            fail++;
            Console.WriteLine("[FAIL] 发布清单测试抛出异常：" + ex.Message);
        }
        finally
        {
            TryDelete(testFile);
            TryDelete(draftFile);
            TryDelete(manifestPath);

            try
            {
                if (Directory.Exists(draftDir) && !Directory.EnumerateFileSystemEntries(draftDir).Any())
                    Directory.Delete(draftDir);
            }
            catch { }
        }

        return (pass, fail);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}
