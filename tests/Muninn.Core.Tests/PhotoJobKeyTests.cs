using Muninn.Core.Looks;
using Muninn.Core.Model;
using Xunit;

namespace Muninn.Core.Tests;

public sealed class PhotoJobKeyTests
{
    private static Clip Photo(string id, string source)
    {
        return new Clip { Id = id, Kind = ClipKind.Photo, Source = source, SourceWidth = 4000, SourceHeight = 3000, Duration = 3 };
    }

    [Fact]
    public void The_job_key_does_not_depend_on_the_order_of_the_list()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "jobkey-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var files = new[] { "a", "b", "c" }.Select(n => Path.Combine(dir, n + ".jpg")).ToArray();
            for (var i = 0; i < files.Length; i++)
            {
                File.WriteAllBytes(files[i], new byte[10 + i]);
            }

            var a = Photo("a", files[0]);
            var b = Photo("b", files[1]);
            var c = Photo("c", files[2]);
            var output = new OutputSettings();
            Assert.Equal(PhotoPipeline.JobKey(new[] { a, b, c }, output, "/cache"), PhotoPipeline.JobKey(new[] { c, a, b }, output, "/cache"));
            Assert.NotEqual(PhotoPipeline.JobKey(new[] { a, b }, output, "/cache"), PhotoPipeline.JobKey(new[] { a, c }, output, "/cache"));
        }
        finally
        {
            TestFiles.DeleteDirectory(dir);
        }
    }
}
