using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Dtp.Api.Data;

/// <summary>供 dotnet ef 在设计时使用；连接串仅用于生成迁移脚本，不连接数据库。</summary>
public sealed class DtpDbContextFactory : IDesignTimeDbContextFactory<DtpDbContext>
{
    public DtpDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Metadata")
                 ?? "Host=localhost;Port=5432;Database=dtp;Username=dtp;Password=dtp";
        var options = new DbContextOptionsBuilder<DtpDbContext>().UseDtpMetadataDatabase(cs).Options;
        return new DtpDbContext(options);
    }
}
