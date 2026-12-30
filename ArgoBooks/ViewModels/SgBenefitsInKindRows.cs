using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One employee in the Appendix 8A list: the year's benefits in kind, which go in IR8A d8, and a button to change them.</summary>
public sealed partial class SgBenefitsPersonRow(string employeeId, string name, string total, bool hasBenefits, Action edit) : ObservableObject
{
    public string EmployeeId { get; } = employeeId;

    public string Name { get; } = name;

    /// <summary>The Appendix 8A total, or empty when the employee has none.</summary>
    public string Total { get; } = total;

    public bool HasBenefits { get; } = hasBenefits;

    [RelayCommand]
    private void Edit() => edit();
}

/// <summary>A place the employer provided to live in, as typed into the Appendix 8A editor.</summary>
public sealed partial class SgAccommodationRow(Action<SgAccommodationRow> remove) : ObservableObject
{
    [ObservableProperty]
    private string _address = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _from;

    [ObservableProperty]
    private DateTimeOffset? _to;

    [ObservableProperty]
    private string _employeesSharing = "1";

    [ObservableProperty]
    private string _rentPaidByEmployer = string.Empty;

    [ObservableProperty]
    private string _rentPaidByEmployee = string.Empty;

    [ObservableProperty]
    private string _utilities = string.Empty;

    [ObservableProperty]
    private string _driver = string.Empty;

    [ObservableProperty]
    private string _servant = string.Empty;

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>One employee's Appendix 8A for a year as boxes to type in: the places to live, the hotel, and items 4a to 4j.</summary>
public sealed partial class SgBenefitsEditor : ObservableObject
{
    private SgBenefitsEditor(string employeeId, string title)
    {
        EmployeeId = employeeId;
        Title = title;
    }

    public string EmployeeId { get; }

    public string Title { get; }

    public ObservableCollection<SgAccommodationRow> Accommodations { get; } = [];

    [ObservableProperty]
    private string _hotelCost = string.Empty;

    [ObservableProperty]
    private string _hotelPaidByEmployee = string.Empty;

    [ObservableProperty]
    private string _leavePassages = string.Empty;

    [ObservableProperty]
    private string _interestPaid = string.Empty;

    [ObservableProperty]
    private string _insurancePremiums = string.Empty;

    [ObservableProperty]
    private string _holidays = string.Empty;

    [ObservableProperty]
    private string _education = string.Empty;

    [ObservableProperty]
    private string _clubFees = string.Empty;

    [ObservableProperty]
    private string _assetGains = string.Empty;

    [ObservableProperty]
    private string _motorVehicle = string.Empty;

    [ObservableProperty]
    private string _carBenefit = string.Empty;

    [ObservableProperty]
    private string _otherBenefits = string.Empty;

    public static SgBenefitsEditor From(Employee employee, SgYearBenefits? benefits)
    {
        var editor = new SgBenefitsEditor(employee.Id, "Benefits in kind for {0}".TranslateFormat(employee.Name));
        if (benefits == null)
            return editor;

        foreach (SgAccommodation place in benefits.Accommodation)
        {
            SgAccommodationRow row = editor.NewRow();
            row.Address = place.Address;
            row.From = place.From == default ? null : new DateTimeOffset(place.From.Date);
            row.To = place.To == default ? null : new DateTimeOffset(place.To.Date);
            row.EmployeesSharing = place.EmployeesSharing.ToString(CultureInfo.InvariantCulture);
            row.RentPaidByEmployer = Text(place.RentPaidByEmployer);
            row.RentPaidByEmployee = Text(place.RentPaidByEmployee);
            row.Utilities = Text(place.Utilities);
            row.Driver = Text(place.Driver);
            row.Servant = Text(place.Servant);
            editor.Accommodations.Add(row);
        }

        editor.HotelCost = Text(benefits.HotelCost);
        editor.HotelPaidByEmployee = Text(benefits.HotelPaidByEmployee);
        editor.LeavePassages = Text(benefits.LeavePassages);
        editor.InterestPaid = Text(benefits.InterestPaid);
        editor.InsurancePremiums = Text(benefits.InsurancePremiums);
        editor.Holidays = Text(benefits.Holidays);
        editor.Education = Text(benefits.Education);
        editor.ClubFees = Text(benefits.ClubFees);
        editor.AssetGains = Text(benefits.AssetGains);
        editor.MotorVehicle = Text(benefits.MotorVehicle);
        editor.CarBenefit = Text(benefits.CarBenefit);
        editor.OtherBenefits = Text(benefits.OtherBenefits);
        return editor;
    }

    [RelayCommand]
    private void AddAccommodation() => Accommodations.Add(NewRow());

    private SgAccommodationRow NewRow() => new(row => Accommodations.Remove(row));

    /// <summary>The year's benefits from what is typed, or the reason it can't be read.</summary>
    public bool TryBuild(int year, out SgYearBenefits? benefits, out string error)
    {
        benefits = null;
        error = "Enter amounts as numbers of zero or more.".Translate();
        var result = new SgYearBenefits { Year = year };
        foreach (SgAccommodationRow row in Accommodations)
        {
            if (string.IsNullOrWhiteSpace(row.Address))
            {
                error = "Enter the address of each place to live.".Translate();
                return false;
            }

            if (row.From is not { } from || row.To is not { } to || to.Date < from.Date || from.Year != year || to.Year != year)
            {
                error = "Each place to live needs dates from and to within {0}.".TranslateFormat(year);
                return false;
            }

            if (!int.TryParse(row.EmployeesSharing.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int sharing) || sharing < 1
                || !TryAmount(row.RentPaidByEmployer, out decimal rent) || !TryAmount(row.RentPaidByEmployee, out decimal rentByEmployee)
                || !TryAmount(row.Utilities, out decimal utilities) || !TryAmount(row.Driver, out decimal driver) || !TryAmount(row.Servant, out decimal servant))
                return false;

            result.Accommodation.Add(new SgAccommodation
            {
                Address = row.Address.Trim(),
                From = from.Date,
                To = to.Date,
                Days = (to.Date - from.Date).Days + 1,
                EmployeesSharing = sharing,
                RentPaidByEmployer = rent,
                RentPaidByEmployee = rentByEmployee,
                Utilities = utilities,
                Driver = driver,
                Servant = servant,
            });
        }

        if (!TryAmount(HotelCost, out decimal hotel) || !TryAmount(HotelPaidByEmployee, out decimal hotelByEmployee)
            || !TryAmount(LeavePassages, out decimal leavePassages) || !TryAmount(InterestPaid, out decimal interest)
            || !TryAmount(InsurancePremiums, out decimal insurance) || !TryAmount(Holidays, out decimal holidays)
            || !TryAmount(Education, out decimal education) || !TryAmount(ClubFees, out decimal clubFees)
            || !TryAmount(AssetGains, out decimal assetGains) || !TryAmount(MotorVehicle, out decimal motorVehicle)
            || !TryAmount(CarBenefit, out decimal car) || !TryAmount(OtherBenefits, out decimal other))
            return false;

        result.HotelCost = hotel;
        result.HotelPaidByEmployee = hotelByEmployee;
        result.LeavePassages = leavePassages;
        result.InterestPaid = interest;
        result.InsurancePremiums = insurance;
        result.Holidays = holidays;
        result.Education = education;
        result.ClubFees = clubFees;
        result.AssetGains = assetGains;
        result.MotorVehicle = motorVehicle;
        result.CarBenefit = car;
        result.OtherBenefits = other;
        benefits = result;
        error = string.Empty;
        return true;
    }

    private static bool TryAmount(string? text, out decimal amount) => SgRemittanceModalViewModel.TryAmount(text, out amount);

    private static string Text(decimal amount) => amount == 0m ? string.Empty : amount.ToString("0.00", CultureInfo.CurrentCulture);
}
