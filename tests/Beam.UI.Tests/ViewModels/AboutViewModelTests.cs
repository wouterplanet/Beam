using Beam.UI.ViewModels;

namespace Beam.UI.Tests.ViewModels;

public sealed class AboutViewModelTests
{
    [Fact]
    public void Notices_include_the_notice_file_and_every_shipped_license_text()
    {
        var notices = AboutViewModel.LoadNotices();

        Assert.StartsWith("# Third-party notices", notices, StringComparison.Ordinal);
        var shipped = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "licenses"), "*.txt");
        Assert.NotEmpty(shipped);
        foreach (var file in shipped)
        {
            Assert.Contains("## " + Path.GetFileName(file), notices, StringComparison.Ordinal);
            Assert.Contains(File.ReadAllText(file).Trim(), notices, StringComparison.Ordinal);
        }
    }
}
