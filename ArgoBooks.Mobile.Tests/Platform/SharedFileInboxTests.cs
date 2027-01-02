using ArgoBooks.Mobile.UI.Platform;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Platform;

public sealed class SharedFileInboxTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "argo-inbox-" + Guid.NewGuid().ToString("N"));

    public SharedFileInboxTests() => Directory.CreateDirectory(_data);

    public void Dispose() => Directory.Delete(_data, recursive: true);

    private SharedFile File(string name)
    {
        var path = Path.Combine(_data, name);
        System.IO.File.WriteAllText(path, "x");
        return new SharedFile(path, name, "image/jpeg", DateTimeOffset.Now);
    }

    [Fact]
    public void Files_still_waiting_survive_the_app_starting_again()
    {
        new SharedFileInbox(_data, () => false).Add([File("a.jpg"), File("b.jpg")]);

        var again = new SharedFileInbox(_data, () => false);

        Assert.Equal(["a.jpg", "b.jpg"], again.Pending.Select(f => f.FileName));
    }

    [Fact]
    public void Taking_the_files_empties_the_inbox_for_good()
    {
        var inbox = new SharedFileInbox(_data, () => false);
        inbox.Add([File("a.jpg")]);

        Assert.Single(inbox.TakeAll());
        Assert.Empty(new SharedFileInbox(_data, () => false).Pending);
    }

    [Fact]
    public void A_file_deleted_while_waiting_is_left_out()
    {
        var gone = File("gone.jpg");
        new SharedFileInbox(_data, () => false).Add([gone, File("kept.jpg")]);
        System.IO.File.Delete(gone.Path);

        Assert.Equal(["kept.jpg"], new SharedFileInbox(_data, () => false).Pending.Select(f => f.FileName));
    }
}
