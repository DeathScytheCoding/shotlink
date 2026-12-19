using Microsoft.Extensions.DependencyInjection;
using Shotlink.Core.DependencyInjection;
using Shotlink.Core.Projects.Export;
using Xunit;

namespace Shotlink.Tests;

public class ReleaseExportRegistrationTests
{
    [Fact]
    public void Core_RegistersOnlyTheSupportedProjectFormat()
    {
        var services = new ServiceCollection();
        services.AddShotlinkCore();

        var exporter = Assert.Single(services, s => s.ServiceType == typeof(IProjectFormatExporter));
        Assert.Equal(typeof(ShotlinkBinManifestExporter), exporter.ImplementationType);
    }

    [Fact]
    public void Core_DoesNotEmbedDeferredResolveTemplate()
    {
        Assert.DoesNotContain(typeof(ShotlinkBinManifestExporter).Assembly.GetManifestResourceNames(),
            name => name.EndsWith(".drb", StringComparison.OrdinalIgnoreCase));
    }
}
