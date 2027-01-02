using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.ViewModels;
using static ArgoBooks.SgPhScreens.SampleData;

namespace ArgoBooks.SgPhScreens;

/// <summary>The studio's BIR users: signing in as the company opens, the new password every 30 days, and the admin's list of people in the BIR window.</summary>
internal static class SgPhUserScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static readonly DateTime Today = new(2027, 1, 1);

    // Nine in the morning in Makati, the moment the studio's users sign in on these screens.
    private static readonly DateTime NowUtc = new(2027, 1, 1, 1, 0, 0, DateTimeKind.Utc);

    private const string Cashier = "Ana Reyes";

    public static void Register(ScreenList list)
    {
        list.Add("39-bir-sign-in", "Sign-in as the studio's company opens, with Jun Dela Cruz chosen on his computer", ShowSignInAsync);
        list.Add("40-bir-new-password", "Jun Dela Cruz's password is 31 days old, so he chooses a new one before he starts", ShowNewPasswordAsync);
        list.Add("41-bir-users", "BIR window, Registration: the people who use the books, their passwords and sign-ins, seen by the admin", ShowUsersAsync);
        list.Add("42-bir-add-person", "The admin adds the studio's cashier with a first password", ShowAddPersonAsync);
    }

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static BirCasModalViewModel Bir => App.SalesTaxModalsViewModel!.Bir;

    private static BirSignInModalViewModel SignIn =>
        ((MainWindowViewModel)typeof(App).GetField("_mainWindowViewModel", Any)!.GetValue(null)!).BirSignInModal;

    private static BirUser User(string name) => BirSignIn.Find(Data, name)!;

    /// <summary>Gives the studio's people passwords for one screen, and takes them away again after it.</summary>
    private static void GivePasswords(ScreenContext context, int mariaDaysOld = 12, int junDaysOld = 9)
    {
        context.Use(SampleBusiness.Studio);
        var cas = Data.Settings.Company.Philippines!.Cas!;
        var users = cas.Users.ToList();
        BirSignIn.SetPassword(User(Owner), "Amorsolo2027", NowUtc.AddDays(-mariaDaysOld), temporary: false);
        User(Owner).Access!.IsAdmin = true;
        BirSignIn.SetPassword(User(Bookkeeper), "Ledger2027", NowUtc.AddDays(-junDaysOld), temporary: false);
        context.OnDone(() =>
        {
            cas.Users.Clear();
            cas.Users.AddRange(users);
            foreach (var user in users)
                user.Access = null;
            BirSignIn.Current = null;
        });
    }

    private static void OpenSignIn(ScreenContext context)
    {
        var signIn = SignIn;
        signIn.NowUtc = NowUtc;
        signIn.Open(Data, StudioName, @"C:\Users\Jun\Documents\Amorsolo Creative Studio.argo");
        context.OnDone(() =>
        {
            signIn.Dismiss();
            signIn.NowUtc = null;
        });
    }

    private static async Task ShowSignInAsync(ScreenContext context)
    {
        GivePasswords(context);
        OpenSignIn(context);
        SignIn.Password = "Ledger2027";
        await context.WaitAsync(900);
    }

    private static async Task ShowNewPasswordAsync(ScreenContext context)
    {
        GivePasswords(context, junDaysOld: 31);
        OpenSignIn(context);
        SignIn.Password = "Ledger2027";
        await SignIn.SignInCommand.ExecuteAsync(null);
        await context.WaitAsync(900);
    }

    private static async Task OpenUsersAsync(ScreenContext context)
    {
        GivePasswords(context);
        var cashier = new BirUser { Name = Cashier, Role = "Cashier. Records collections at the front desk." };
        BirSignIn.SetPassword(cashier, "Counter2026", NowUtc.AddDays(-20), temporary: false);
        cashier.Access!.FailedSignIns = BirSignIn.MaxFailedSignIns;
        cashier.Access.LockedOn = NowUtc.AddHours(-16);
        Data.Settings.Company.Philippines!.Cas!.Users.Add(cashier);

        BirSignIn.StartSession(User(Bookkeeper), "FRONT-DESK", NowUtc.AddMinutes(-40));
        BirSignIn.Current = BirSignIn.StartSession(User(Owner), "STUDIO-PC", NowUtc);

        context.ShowAppPage("SalesTax");
        await context.WaitAsync(800);
        Bir.AsOf = Today;
        Bir.Open(0);
        await context.WaitAsync(900);
    }

    private static async Task ShowUsersAsync(ScreenContext context)
    {
        await OpenUsersAsync(context);
        context.ScrollTo("People who use the books", 24);
        await context.WaitAsync(300);
    }

    private static async Task ShowAddPersonAsync(ScreenContext context)
    {
        await OpenUsersAsync(context);
        // The cashier is the person being added here, so she isn't on the list yet.
        Data.Settings.Company.Philippines!.Cas!.Users.RemoveAll(u => u.Name == Cashier);
        Bir.Open(0);
        context.ScrollTo("People who use the books", 24);
        Bir.AddUserCommand.Execute(null);
        Bir.EditName = Cashier;
        Bir.EditRole = "Cashier. Records collections at the front desk.";
        Bir.EditPassword = "Counter2027";
        Bir.EditConfirm = "Counter2027";
        context.OnDone(() =>
        {
            Bir.EditPassword = string.Empty;
            Bir.EditConfirm = string.Empty;
            Bir.IsUserEditorOpen = false;
        });
        await context.WaitAsync(900);
    }
}
