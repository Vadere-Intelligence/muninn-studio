using System.IO;
using System.Threading;

/// <summary>Clean-up helpers shared by every test project.</summary>
internal static class TestFiles
{
    /// <summary>
    /// Deletes a test's temporary folder. On Windows a scanner (Defender, the search indexer) or a just-closed
    /// child process may still hold a freshly written file for a moment, so the delete is retried; a folder that
    /// still cannot be removed is left behind rather than failing a test that already passed.
    /// </summary>
    public static void DeleteDirectory(string path)
    {
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(150 * attempt);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(150 * attempt);
            }
        }
    }
}
