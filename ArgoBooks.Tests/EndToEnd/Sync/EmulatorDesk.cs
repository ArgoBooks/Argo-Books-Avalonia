using System.Text.Json;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Tests.Mobile.V2;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>Runs only when a person sets ARGO_EMULATOR_DESK, because it plays the computer for a phone on an emulator until told to stop.</summary>
public sealed class EmulatorDeskFactAttribute : FactAttribute
{
    public EmulatorDeskFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EmulatorDesk.FolderVariable)))
            Skip = $"Set {EmulatorDesk.FolderVariable} to a control folder to play the computer for the emulator.";
    }
}

/// <summary>
/// The computer for a phone on the emulator: the sample company synced by the app's own loop against a sync router the emulator reaches.
/// Files dropped in the control folder steer it: pair, run, revoke and stop.
/// </summary>
[Trait("Category", "Manual")]
public sealed class EmulatorDesk
{
    public const string FolderVariable = "ARGO_EMULATOR_DESK";
    public const string ServerVariable = "ARGO_EMULATOR_SERVER";
    public const string SampleVariable = "ARGO_EMULATOR_SAMPLE";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [EmulatorDeskFact]
    public async Task PlayTheComputerUntilStopped()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable)!.Trim();
        var server = SyncServer.External(Environment.GetEnvironmentVariable(ServerVariable) ?? "http://127.0.0.1:8765");
        Directory.CreateDirectory(folder);
        var log = Path.Combine(folder, "desk.log");

        var identityFile = Path.Combine(folder, "device.txt");
        if (!File.Exists(identityFile))
            await File.WriteAllTextAsync(identityFile, HarnessDesktop.NewDeviceIdentity());
        var identity = (await File.ReadAllTextAsync(identityFile)).Trim();

        var file = Path.Combine(folder, "Sample Company.argo");
        var fresh = !File.Exists(file);
        if (fresh)
            File.Copy(Environment.GetEnvironmentVariable(SampleVariable) ?? throw new InvalidOperationException($"Set {SampleVariable} to the built sample company."), file);

        // The app always has a rate service; here every day is priced at one, so reports don't wait for rates the harness can't fetch.
        var today = DateTime.Today;
        SnapshotV2TestSupport.UseRates("CAD", Enumerable.Range(0, 3 * 366).Select(d => (today.AddDays(-d), 1m)));

        await using var desk = await HarnessDesktop.OpenAsync(server, file, identity);
        // The app moves the sample to today, converts it and files its past returns when it opens it; with no rate service here, a dollar is a dollar.
        var prepared = Path.Combine(folder, "prepared.txt");
        if (fresh || !File.Exists(prepared))
        {
            if (fresh)
                SampleCompanyService.TimeShiftSampleData(desk.Data);
            SampleCompanyService.ConvertAtShiftedDates(desk.Data, (_, _) => 1m);
            SampleCompanyService.FileSampleReturns(desk.Data, DateTime.Today, desk.Data.Settings.Localization.Currency ?? "CAD", (usd, _) => usd, desk.Rules);
            desk.Data.MarkAsModified();
            await desk.SaveAsync();
            await File.WriteAllTextAsync(prepared, DateTime.Now.ToString("O"));
        }
        Write(log, $"opened {file}, company uid {desk.Data.Settings.MobileSync.CompanyUid ?? "none"}");

        var next = DateTime.UtcNow;
        while (!Take(folder, "stop"))
        {
            if (Take(folder, "pair"))
                await PairAsync(desk, folder, log);
            if (Take(folder, "revoke"))
            {
                foreach (var device in await desk.DevicesAsync())
                    await desk.RevokeAsync(device.Id);
                Write(log, "revoked every phone");
            }

            var asked = Take(folder, "run");
            if ((asked || (DateTime.UtcNow >= next && !File.Exists(Path.Combine(folder, "pause")))) && desk.Data.Settings.MobileSync.CompanyUid != null)
            {
                await RunAsync(desk, folder, log);
                next = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            }

            await Task.Delay(500);
        }

        Write(log, "stopped");
    }

    private static async Task PairAsync(HarnessDesktop desk, string folder, string log)
    {
        var (token, shortCode, qr) = await desk.ConnectPhoneAsync();
        await File.WriteAllTextAsync(Path.Combine(folder, "pairing.txt"), $"{PairingCode.Format(shortCode)}\n{qr}\n");
        Write(log, $"pairing code {PairingCode.Format(shortCode)}");
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(20);
        while (true)
        {
            try
            {
                var run = await desk.FinishPairingAsync(token);
                Write(log, "paired: " + Describe(run));
                return;
            }
            catch (TimeoutException) when (DateTime.UtcNow < deadline && !File.Exists(Path.Combine(folder, "stop")))
            {
            }
        }
    }

    private static async Task RunAsync(HarnessDesktop desk, string folder, string log)
    {
        PhoneSyncRun run;
        try
        {
            run = await desk.RunAsync();
        }
        catch (Exception ex)
        {
            Write(log, "run threw " + ex);
            return;
        }

        if (run.Batch is { Items.Count: > 0 } || run.Acknowledged.Count > 0 || run.Errors.Count > 0 || run.Stopped != PhoneSyncStop.None || run.Uploaded)
            Write(log, Describe(run));

        var data = desk.Data;
        var state = new
        {
            at = DateTime.Now.ToString("HH:mm:ss"),
            expenses = data.Expenses.Where(e => e.PhoneUid != null).Select(e => new { e.Id, e.PhoneUid, e.Description, e.Total, e.ReceiptId, e.Date }),
            revenues = data.Revenues.Where(r => r.PhoneUid != null).Select(r => new { r.Id, r.PhoneUid, r.Description, r.Total, r.ReceiptId, r.Date }),
            trips = data.Trips.Where(t => t.PhoneUid != null).Select(t => new { t.Id, t.PhoneUid }),
            payments = data.Payments.Where(p => p.PhoneUid != null).Select(p => new { p.Id, p.PhoneUid, p.InvoiceId, p.Amount }),
            invoices = data.Invoices.Where(i => i.PhoneUid != null).Select(i => new { i.Id, i.PhoneUid, i.InvoiceNumber, i.Total }),
            receipts = data.Receipts.Where(r => r.PhoneUid != null).Select(r => new { r.Id, r.PhoneUid, r.TransactionId }),
            copies = data.PhoneSync.RecentResults.Select(r => r.OpId).Distinct().ToDictionary(id => id, desk.CopiesOf),
            results = data.PhoneSync.RecentResults.Select(r => new { r.OpId, Status = r.Status.ToString(), r.Code, r.Message, r.RecordKind, r.RecordId, r.RecordLabel })
        };
        await File.WriteAllTextAsync(Path.Combine(folder, "state.json"), JsonSerializer.Serialize(state, Indented));
    }

    private static string Describe(PhoneSyncRun run) =>
        $"stopped={run.Stopped} booked={run.Batch?.Items.Count ?? 0} saved={run.Saved} acked={run.Acknowledged.Count} uploaded={run.Uploaded}"
        + (run.Errors.Count > 0 ? " errors: " + string.Join(" | ", run.Errors.Select(e => e.Message)) : string.Empty);

    private static bool Take(string folder, string command)
    {
        var path = Path.Combine(folder, command);
        if (!File.Exists(path))
            return false;
        if (command != "stop")
            File.Delete(path);
        return true;
    }

    private static void Write(string log, string line) =>
        File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
}
