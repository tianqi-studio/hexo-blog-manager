namespace HexoBlogManager.Models;

/// <summary>
/// 内容类型。三者共用同一套 front-matter 解析与编辑器，只是所在目录与保存规则不同：
/// · Post  —— source/_posts，会被 hexo generate 输出为文章页
/// · Draft —— source/_drafts，hexo generate 默认不输出，需要「发布」后移到 _posts
/// · Page  —— source 下除 _posts 之外的 .md（如 about/index.md），输出为独立页面
/// </summary>
public enum PostKind
{
    Post,
    Draft,
    Page
}
