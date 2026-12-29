namespace Dtp.Api.Catalog;

/// <summary>目录排序与状态归并的纯规则（可做表驱动测试）。</summary>
public static class CatalogRules
{
    /// <summary>
    /// 01 F-01-04：首页按用户选择的感兴趣场景把对应场景排在前面（保持选择顺序），其余保持原顺序。
    /// </summary>
    public static List<T> OrderByInterests<T>(IEnumerable<T> items, Func<T, string> slugOf, IEnumerable<string> interests)
    {
        var all = items.ToList();
        var orderedInterests = interests.Distinct().ToList();
        var interestSet = orderedInterests.ToHashSet();
        var preferred = new List<T>();
        foreach (var slug in orderedInterests)
        {
            preferred.AddRange(all.Where(x => slugOf(x) == slug));
        }
        preferred.AddRange(all.Where(x => !interestSet.Contains(slugOf(x))));
        return preferred;
    }

    public const string MyNotStarted = "not_started";
    public const string MyInProgress = "in_progress";
    public const string MyCompleted = "completed";

    /// <summary>
    /// 实验卡片上的“我的状态”：已完成优先；否则有进行中的尝试取最新完成度；否则未开始。
    /// </summary>
    public static (string State, decimal Completion) MyStatus(IEnumerable<MyAttempt> attempts)
    {
        var list = attempts.ToList();
        if (list.Any(a => a.IsCompleted))
        {
            return (MyCompleted, 100m);
        }
        var active = list.Where(a => a.IsActive).OrderByDescending(a => a.Id).FirstOrDefault();
        if (active is not null)
        {
            return (MyInProgress, active.Completion);
        }
        return (MyNotStarted, 0m);
    }
}

public sealed record MyAttempt(long Id, bool IsCompleted, bool IsActive, decimal Completion);
