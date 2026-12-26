using ThixShot.Integration;
using Xunit;

namespace ThixShot.Tests;

/// <summary>An update that cannot work is not downloaded and tried anew every six hours.</summary>
public sealed class UpdateFailureTests
{
    [Fact]
    public void A_version_whose_installation_failed_is_not_installed_automatically_again()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "0.1.7");
            Assert.True(UpdateService.WasAttempted(file, "0.1.7"));
            Assert.False(UpdateService.WasAttempted(file, "0.1.8")); // the next one gets its own try
        }
        finally
        {
            File.Delete(file);
        }

        Assert.False(UpdateService.WasAttempted(file, "0.1.7"));
    }

    [Fact]
    public void An_app_is_replaced_only_where_this_person_may_write()
    {
        var bundle = Path.Combine(Path.GetTempPath(), "ThixShot.app");
        var folder = Path.GetDirectoryName(bundle)!;
        Assert.True(PackageInstaller.CanReplace(bundle, _ => true));
        Assert.False(PackageInstaller.CanReplace(bundle, path => path != folder));
        Assert.False(PackageInstaller.CanReplace(bundle, path => path != bundle));
        Assert.False(PackageInstaller.CanReplace(null, _ => true));
    }
}
