namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Checks South African identity, income tax and employer reference numbers with the check digits SARS and the Department of Labour publish.</summary>
public static class ZaIdNumbers
{
    /// <summary>A 13-digit identity number whose last digit passes SARS's modulus check (BRS 8.3).</summary>
    public static bool IsValidIdNumber(string? id)
    {
        string value = id?.Trim() ?? string.Empty;
        if (!AllDigits(value, 13))
        {
            return false;
        }

        int odd = 0;
        int even = 0;
        for (int i = 0; i < 12; i += 2)
        {
            odd += value[i] - '0';
            even = even * 10 + (value[i + 1] - '0');
        }

        int total = odd + DigitSum(even * 2);
        return (10 - total % 10) % 10 == value[12] - '0';
    }

    /// <summary>The date of birth in a valid identity number's first six digits, read as this century unless that date is after today.</summary>
    public static DateTime? BirthDate(string? id, DateTime today)
    {
        if (!IsValidIdNumber(id))
        {
            return null;
        }

        string value = id!.Trim();
        int yy = int.Parse(value[..2]);
        int month = int.Parse(value[2..4]);
        int day = int.Parse(value[4..6]);
        return DateOrNull(2000 + yy, month, day) is { } born && born <= today.Date ? born : DateOrNull(1900 + yy, month, day);
    }

    /// <summary>A 10-digit income tax number starting with 0, 1, 2, 3 or 9 that passes SARS's modulus 10 check (BRS 8.1).</summary>
    public static bool IsValidTaxNumber(string? number)
    {
        string value = number?.Trim() ?? string.Empty;
        return AllDigits(value, 10) && (value[0] is '0' or '1' or '2' or '3' or '9') && PassesModulus10(value);
    }

    /// <summary>A PAYE reference: 7 and nine digits, checked with the 7 read as 4 (BRS 8.2).</summary>
    public static bool IsValidPayeReference(string? number) => IsValidSarsReference(number, '7');

    /// <summary>An SDL reference: L and nine digits, checked with the L read as 4 (BRS 8.2).</summary>
    public static bool IsValidSdlReference(string? number) => IsValidSarsReference(number, 'L');

    /// <summary>The UIF reference SARS issues: U and nine digits, checked with the U read as 4 (BRS 8.2).</summary>
    public static bool IsValidSarsUifReference(string? number) => IsValidSarsReference(number, 'U');

    /// <summary>A Department of Labour UIF reference as printed: seven or eight digits, with an optional slash before the last one.</summary>
    public static bool IsValidLabourUifReference(string? number)
    {
        string value = number?.Trim() ?? string.Empty;
        int slash = value.IndexOf('/');
        if (slash >= 0 && slash != value.Length - 2)
        {
            return false;
        }

        string digits = value.Replace("/", string.Empty);

        // The Department of Labour publishes a check digit only for six digits and a check digit, so eight digits are taken as typed.
        if (digits.Length == 8)
        {
            return AllDigits(digits, 8);
        }

        if (!AllDigits(digits, 7))
        {
            return false;
        }

        int[] weights = [2, 4, 5, 7, 8, 2];
        int total = 0;
        for (int i = 0; i < 6; i++)
        {
            total += (digits[i] - '0') * weights[i] % 11;
        }

        return (total < 10 ? total : total % 10) == digits[6] - '0';
    }

    /// <summary>The reference as the UIF declaration file writes it: digits only, zero filled from the left to nine.</summary>
    public static string LabourUifFileReference(string number)
    {
        if (!IsValidLabourUifReference(number))
        {
            throw new ArgumentException("The Department of Labour UIF reference isn't valid.", nameof(number));
        }

        return number.Trim().Replace("/", string.Empty).PadLeft(9, '0');
    }

    /// <summary>The UIF declaration file's name: the reference's last eight digits, a dot and the three-digit file number.</summary>
    public static string LabourUifFileName(string number, int fileNumber)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fileNumber, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fileNumber, 999);
        return $"{LabourUifFileReference(number)[1..]}.{fileNumber:D3}";
    }

    private static bool IsValidSarsReference(string? number, char letter)
    {
        string value = number?.Trim() ?? string.Empty;
        return value.Length == 10 && value[0] == letter && AllDigits(value[1..], 9) && PassesModulus10("4" + value[1..]);
    }

    private static bool PassesModulus10(string tenDigits)
    {
        int total = 0;
        for (int i = 0; i < 9; i++)
        {
            int digit = tenDigits[i] - '0';
            if (i % 2 == 0)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            total += digit;
        }

        return (10 - total % 10) % 10 == tenDigits[9] - '0';
    }

    private static bool AllDigits(string value, int length) => value.Length == length && value.All(char.IsAsciiDigit);

    private static int DigitSum(int value)
    {
        int sum = 0;
        for (; value > 0; value /= 10)
        {
            sum += value % 10;
        }

        return sum;
    }

    private static DateTime? DateOrNull(int year, int month, int day) =>
        month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateTime(year, month, day) : null;
}
