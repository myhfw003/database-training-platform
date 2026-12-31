using Dtp.Api.Admin;

namespace Dtp.Api.Common;

/// <summary>前端引导类功能的全局开关（管理端「平台配置」可改；指导性功能，不涉及权限）。</summary>
public static class FeaturesEndpoints
{
    public static void MapFeatureEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/features", (PlatformSettingsStore store) =>
        {
            var s = store.Load();
            return Results.Json(new
            {
                onboardingEnabled = s.OnboardingEnabled,
                studyGuideEnabled = s.StudyGuideEnabled,
                reviewEnabled = s.ReviewEnabled,
                maxActiveAttempts = s.MaxActiveAttempts,
            });
        }).RequireAuthorization();
    }
}
