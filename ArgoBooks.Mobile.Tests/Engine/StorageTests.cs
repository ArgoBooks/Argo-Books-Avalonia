using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Mobile.V2.Storage;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Engine;

public class StorageTests
{
    // Flips a byte inside the sealed part of a file, as damage on the disk would.
    internal static void Damage(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bytes[^3] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
    }

    private static LocalVault NewVault() => LocalVault.FromKey(RandomNumberGenerator.GetBytes(32));

    private static byte[] Json(long revision) => SyncJson.Serialize(Books.Make(revision));

    [Fact]
    public void A_crash_between_the_temp_write_and_the_rename_keeps_the_old_file()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "state.json");
        AtomicFile.Write(path, "old"u8);

        AtomicFile.BeforeReplace.Value = _ => throw new IOException("The app was killed.");
        try
        {
            Assert.Throws<IOException>(() => AtomicFile.Write(path, "new"u8));
        }
        finally
        {
            AtomicFile.BeforeReplace.Value = null;
        }

        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(temp.Path));
    }

    [Fact]
    public void The_books_cache_keeps_the_copy_shown_when_saving_a_new_one_is_cut_short()
    {
        using var temp = new TempFolder();
        var cache = new SnapshotCache(temp.Path, NewVault(), EngineHarness.Uid);
        cache.SaveCurrent(Json(1), new CacheHeader { UpdatedAt = "2026-12-01T09:00:00Z" });

        AtomicFile.BeforeReplace.Value = _ => throw new IOException("The app was killed.");
        try
        {
            Assert.Throws<IOException>(() => cache.SaveCurrent(Json(2), new CacheHeader { UpdatedAt = "2026-12-01T09:00:01Z" }));
        }
        finally
        {
            AtomicFile.BeforeReplace.Value = null;
        }

        var shown = cache.LoadCurrent(out var fellBack)!;
        Assert.Equal(1, shown.Snapshot.Revision);
        Assert.Equal("2026-12-01T09:00:00Z", shown.UpdatedAt);
        Assert.False(fellBack);
    }

    [Fact]
    public void A_damaged_copy_of_the_books_falls_back_to_the_one_before_it()
    {
        using var temp = new TempFolder();
        var cache = new SnapshotCache(temp.Path, NewVault(), EngineHarness.Uid);
        cache.SaveCurrent(Json(1), new CacheHeader());
        cache.SaveCurrent(Json(2), new CacheHeader());

        Damage(Path.Combine(temp.Path, "snapshot.bin"));
        var shown = cache.LoadCurrent(out var fellBack)!;
        Assert.Equal(1, shown.Snapshot.Revision);
        Assert.True(fellBack);

        Damage(Path.Combine(temp.Path, "snapshot.prev.bin"));
        Assert.Throws<CacheUnreadableException>(() => cache.LoadCurrent(out _));
    }

    [Fact]
    public void Books_saved_for_one_company_do_not_open_as_another()
    {
        using var temp = new TempFolder();
        var vault = NewVault();
        new SnapshotCache(temp.Path, vault, "company-a").SaveCurrent(Json(1), new CacheHeader());

        Assert.Throws<CacheUnreadableException>(() => new SnapshotCache(temp.Path, vault, "company-b").LoadCurrent(out _));
    }

    [Fact]
    public void The_local_vault_tells_a_lost_key_from_damage()
    {
        var vault = NewVault();
        var sealedBytes = vault.Seal("receipt"u8, "op|company-a|1", gzip: true);
        Assert.Equal("receipt", Encoding.UTF8.GetString(vault.Open(sealedBytes, "op|company-a|1")));

        var otherKey = Assert.Throws<LocalVaultException>(() => NewVault().Open(sealedBytes, "op|company-a|1"));
        Assert.True(otherKey.OtherKey);

        var damaged = (byte[])sealedBytes.Clone();
        damaged[^1] ^= 0x01;
        Assert.False(Assert.Throws<LocalVaultException>(() => vault.Open(damaged, "op|company-a|1")).OtherKey);
        Assert.False(Assert.Throws<LocalVaultException>(() => vault.Open(sealedBytes, "op|company-a|2")).OtherKey);
    }

    [Fact]
    public async Task The_local_key_is_made_once_and_found_again()
    {
        var store = new InMemorySecureStore();
        var first = await LocalVault.OpenAsync(store);
        var second = await LocalVault.OpenAsync(store);

        var sealedBytes = first.Seal("books"u8, "snapshot|company-a");
        Assert.Equal("books", Encoding.UTF8.GetString(second.Open(sealedBytes, "snapshot|company-a")));
    }

    [Fact]
    public void A_damaged_sync_state_starts_over()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "state.json");
        File.WriteAllText(path, "{ not json");

        var state = CompanySyncState.Load(path);

        Assert.False(state.Revoked);
        Assert.Null(state.KnownUpdatedAt);
    }

    [Fact]
    public void A_folder_holding_only_a_record_from_a_save_cut_short_is_moved_into_place()
    {
        using var temp = new TempFolder();
        var vault = NewVault();
        var store = new OpStore(temp.Path, vault, EngineHarness.Uid);
        var record = new OpRecord
        {
            Id = "op-1", CompanyUid = EngineHarness.Uid, Kind = PhoneOpKinds.TripAdd, State = PendingState.Ready, Title = "Client office"
        };
        store.Create(record, []);
        Directory.Move(store.FolderOf("op-1"), Path.Combine(temp.Path, ".incoming-op-1"));
        Directory.CreateDirectory(Path.Combine(temp.Path, ".incoming-op-2"));
        Directory.CreateDirectory(Path.Combine(temp.Path, ".trash-op-3-abcdef"));

        var loaded = Assert.Single(store.LoadAll(EngineHarness.Start));

        Assert.Equal("op-1", loaded.Id);
        Assert.Equal(PendingState.Ready, loaded.State);
        Assert.True(Directory.Exists(store.FolderOf("op-1")));
        Assert.Equal(new[] { store.FolderOf("op-1") }, Directory.GetDirectories(temp.Path));
    }
}
