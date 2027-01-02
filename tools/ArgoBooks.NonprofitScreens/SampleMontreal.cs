using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;

namespace ArgoBooks.NonprofitScreens;

/// <summary>Les Ateliers de musique Villeray, a registered charity in Montréal whose receipts print in French, with four donors.</summary>
internal static class SampleMontreal
{
    public const string Name = "Les Ateliers de musique Villeray";
    public const string Signatory = "Isabelle Fortin";

    public static readonly Sample Organization = new(Name, Fill, Signatory);

    public static readonly DateTime GalaDay = new(2026, 10, 17);

    /// <summary>A year of monthly gifts and a holiday gift, on one annual receipt.</summary>
    public static Customer AnnualDonor { get; private set; } = null!;

    /// <summary>Two tickets to the benefit dinner, receipted in October with the dinner as the advantage.</summary>
    public static Customer GalaDonor { get; private set; } = null!;

    /// <summary>A donated piano, receipted in April at its appraised value.</summary>
    public static Customer PianoDonor { get; private set; } = null!;

    /// <summary>An English-speaking donor in Westmount, whose receipt the screens print in both languages.</summary>
    public static Customer WestmountDonor { get; private set; } = null!;

    public static void Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = Name;
        company.BusinessType = CompanyInfo.Charity;
        company.Country = "Canada";
        company.ProvinceState = "QC";
        company.City = "Montréal";
        company.Address = "7378, rue Saint-Hubert";
        company.PostalCode = "H2R 2N4";
        company.Email = "tresorerie@ateliersvilleray.ca";
        company.Phone = "514 555-0186";
        company.SalesTaxRegistrations = [];
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Localization.DateFormat = "YYYY-MM-DD";

        var book = new SampleBook(data, "CAD");
        var books = book.Books;
        books.Funds.Add(new Fund
        {
            Id = "FND-001", Name = "Fonds général", Kind = FundKind.Unrestricted, OpeningBalance = 18_420m, OpeningDate = new DateTime(2026, 1, 1),
            Purpose = "Cours de musique, location des salles et instruments prêtés aux élèves."
        });

        var gifts = book.Category(CategoryType.Revenue, "Dons de particuliers", "💝");
        var benefit = book.Category(CategoryType.Revenue, "Activités de financement", "🎟️");
        var inKind = book.Category(CategoryType.Revenue, "Dons de biens", "🎹");
        var fees = book.Category(CategoryType.Revenue, "Droits d’inscription aux cours", "🎼");
        var teachers = book.Category(CategoryType.Expense, "Cachets des professeurs", "👥");
        var rent = book.Category(CategoryType.Expense, "Loyer des salles", "🏠");
        var instruments = book.Category(CategoryType.Expense, "Entretien des instruments", "🛠️");

        AnnualDonor = book.Customer("Sylvie M. Tremblay", "8120, rue De Gaspé", "Montréal", "QC", "H2P 2J9", "Canada", "sylvie.tremblay@villeraymail.ca");
        GalaDonor = book.Customer("Jean-François L. Gagnon", "455, rue Jarry Est", "Montréal", "QC", "H2P 1V1", "Canada", "jf.gagnon@villeraymail.ca");
        PianoDonor = book.Customer("Hélène Bouchard-Roy", "7915, avenue De Chateaubriand", "Montréal", "QC", "H2R 2M5", "Canada");
        WestmountDonor = book.Customer("David K. Rosenberg", "412 Roslyn Avenue", "Westmount", "QC", "H3Z 2L7", "Canada", "d.rosenberg@mountroyalmail.ca");

        for (var month = 1; month <= 12; month++)
            book.Revenue(new DateTime(2026, month, 1), gifts, 25m, "Don mensuel", AnnualDonor, gift: new DonationGift(), method: PaymentMethod.CreditCard);
        book.Revenue(new DateTime(2026, 12, 15), gifts, 200m, "Don des Fêtes", AnnualDonor, gift: new DonationGift(), method: PaymentMethod.Check);

        book.Revenue(new DateTime(2026, 3, 8), gifts, 250m, "Don", WestmountDonor, gift: new DonationGift(), method: PaymentMethod.Check);
        book.Revenue(new DateTime(2026, 6, 14), gifts, 250m, "Don", WestmountDonor, gift: new DonationGift(), method: PaymentMethod.Check);
        book.Revenue(new DateTime(2026, 11, 29), gifts, 500m, "Don de fin d’année", WestmountDonor, gift: new DonationGift(), method: PaymentMethod.Check);

        var piano = book.Revenue(new DateTime(2026, 4, 11), inKind, 3_200m, "Piano droit Yamaha U1", PianoDonor, method: PaymentMethod.Other,
            gift: new DonationGift
            {
                IsNonCash = true,
                PropertyDescription = "Piano droit Yamaha U1 (1998), noir poli, numéro de série 4512379, en bon état",
                AppraiserName = "Atelier de pianos Desrosiers inc.",
                AppraiserAddress = "2145, rue Jean-Talon Est, Montréal (Québec) H2E 1V6"
            });
        books.Receipts.Add(new DonationReceipt
        {
            Number = "2026-0001", DonorId = PianoDonor.Id, Kind = DonationReceiptKind.NonCash, GiftYear = 2026, GiftDate = piano.Date,
            IssuedOn = new DateTime(2026, 4, 30), SentOn = new DateTime(2026, 4, 30), GiftAmount = 3_200m, EligibleAmount = 3_200m,
            PropertyDescription = piano.Gift!.PropertyDescription, AppraiserName = piano.Gift.AppraiserName, AppraiserAddress = piano.Gift.AppraiserAddress,
            RevenueIds = [piano.Id], Delivery = ReceiptDelivery.Mail
        });

        var tickets = book.Revenue(GalaDay, benefit, 500m, "Billets pour la soirée-bénéfice", GalaDonor, method: PaymentMethod.CreditCard, quantity: 2,
            gift: new DonationGift { AdvantageAmount = 170m, AdvantageDescription = "Souper-bénéfice pour deux, 85 $ par personne" });
        books.Receipts.Add(new DonationReceipt
        {
            Number = "2026-0002", DonorId = GalaDonor.Id, Kind = DonationReceiptKind.Single, GiftYear = 2026, GiftDate = GalaDay,
            IssuedOn = new DateTime(2026, 10, 30), SentOn = new DateTime(2026, 10, 30), GiftAmount = 500m, AdvantageAmount = 170m,
            AdvantageDescription = tickets.Gift!.AdvantageDescription, EligibleAmount = 330m, RevenueIds = [tickets.Id], Delivery = ReceiptDelivery.Email
        });

        foreach (var (day, amount, session) in new[]
                 {
                     (new DateTime(2026, 1, 12), 14_850m, "Session d’hiver"), (new DateTime(2026, 4, 13), 12_600m, "Session de printemps"),
                     (new DateTime(2026, 9, 8), 16_200m, "Session d’automne")
                 })
            book.Revenue(day, fees, amount, $"{session}, inscriptions (lot)", method: PaymentMethod.CreditCard);

        book.Expenses(31_200m, 12, new DateTime(2026, 1, 30), new DateTime(2026, 12, 18), teachers, d => $"Cachets des professeurs, {d:yyyy-MM}", seed: 61);
        book.Expenses(10_800m, 12, new DateTime(2026, 1, 1), new DateTime(2026, 12, 1), rent, d => $"Loyer des salles, {d:yyyy-MM}", seed: 62);
        book.Expenses(1_940m, 3, new DateTime(2026, 2, 20), new DateTime(2026, 9, 25), instruments, _ => "Accord et entretien des pianos", seed: 63);

        company.Nonprofit = new NonprofitSetup
        {
            RegistrationNumber = "81934 5527 RR0001",
            NameOnFile = Name,
            AddressOnFile = "7378, rue Saint-Hubert\nMontréal (Québec)  H2R 2N4",
            ReceiptLocality = "Montréal (Québec)",
            SignatoryName = Signatory,
            SignatoryTitle = "Trésorière",
            SignatureFileName = Sample.SignatureFile,
            ReceiptPrefix = "2026-",
            NextReceiptNumber = 3,
            MinimumToReceipt = 20m,
            Functions =
            [
                new ExpenseFunctionSplit { CategoryId = teachers.Id },
                new ExpenseFunctionSplit { CategoryId = rent.Id, ProgramPercent = 90, ManagementPercent = 10 },
                new ExpenseFunctionSplit { CategoryId = instruments.Id }
            ]
        };
        book.Renumber();
    }
}
