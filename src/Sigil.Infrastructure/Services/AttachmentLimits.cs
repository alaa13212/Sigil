using Sigil.Application.Interfaces;

namespace Sigil.Infrastructure.Services;

internal class AttachmentLimits(IProjectConfigService projectConfig, IAppConfigService appConfig) : IAttachmentLimits
{
    private const long Megabyte = 1024 * 1024;

    public long MaxFileBytes(int projectId) =>
        Math.Max(0, projectConfig.AttachmentMaxFileMegabytes(projectId) ?? appConfig.AttachmentDefaultMaxFileMegabytes) * Megabyte;

    public long MaxTotalBytes(int projectId) =>
        Math.Max(0, projectConfig.AttachmentMaxTotalMegabytes(projectId) ?? appConfig.AttachmentDefaultMaxTotalMegabytes) * Megabyte;
}
