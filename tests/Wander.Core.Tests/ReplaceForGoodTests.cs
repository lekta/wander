using Wander.Core.FileSystem;
using Wander.Core.Logging;
using Wander.Core.Tests.Fakes;
using Wander.Core.Undo;

namespace Wander.Core.Tests;

public class ReplaceForGoodTests {
    [Fact]
    public void Landed_AFolderWithReadOnlyInside_GoesWhole() {
        // The "yes" to replacing for good covers what is read-only in the
        // replaced folder (decision of 2026-11-24): nothing stays under the
        // scratch name.
        var fs = new FakeFileSystem();
        const string scratch = @"C:\dst\pics.wander-replace";
        fs.Directories.Add(scratch);
        fs.Files[scratch + @"\ro.jpg"] = new byte[] { 1 };
        fs.ReadOnly.Add(scratch + @"\ro.jpg");
        var replace = new ReplaceForGood(fs, new FakeConflictResolver(), new UndoService(), NullLogger.Instance);

        replace.Landed(new SetAside(@"C:\dst\pics", scratch));

        Assert.False(fs.DirectoryExists(scratch));
        Assert.False(fs.FileExists(scratch + @"\ro.jpg"));
    }
}
