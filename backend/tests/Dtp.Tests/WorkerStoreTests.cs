using Dtp.Worker.Executor;

namespace Dtp.Tests;

public class WorkerStoreTests
{
    [Fact]
    public void Short_audit_text_is_kept_as_is()
    {
        var text = new string('a', 1000);
        var (stored, truncated) = WorkerStore.TruncateAuditText(text);
        Assert.False(truncated);
        Assert.Equal(text, stored);
    }

    [Fact]
    public void Long_audit_text_keeps_head_and_tail_and_is_marked_truncated()
    {
        var text = new string('H', 3000) + new string('中', 3000) + new string('T', 3000);
        var (stored, truncated) = WorkerStore.TruncateAuditText(text);
        Assert.True(truncated);
        Assert.StartsWith(new string('H', 1024), stored);
        Assert.EndsWith(new string('T', 1024), stored);
        Assert.Contains("[截断]", stored);
        Assert.True(stored.Length < text.Length);
    }

    [Fact]
    public void Multibyte_text_just_over_limit_is_truncated_safely()
    {
        var text = new string('中', 3000); // 9000 字节 > 8192
        var (stored, truncated) = WorkerStore.TruncateAuditText(text);
        Assert.True(truncated);
        Assert.Contains("[截断]", stored);
    }
}
