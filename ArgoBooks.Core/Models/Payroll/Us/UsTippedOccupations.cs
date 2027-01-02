namespace ArgoBooks.Core.Models.Payroll.Us;

/// <summary>The Treasury Tipped Occupation Codes that W-2 box 14b reports.</summary>
public static class UsTippedOccupations
{
    /// <summary>The box 14b code for a job that is not on the Treasury list.</summary>
    public const string NotListed = "000";

    public static IReadOnlyList<string> Codes { get; } =
    [
        "101", "102", "103", "104", "105", "106", "107", "108", "109", "110",
        "201", "202", "203", "204", "205", "206", "207", "208", "209", "210", "211",
        "301", "302", "303", "304",
        "401", "402", "403", "404", "405", "406", "407", "408", "409",
        "501", "502", "503", "504", "505", "506", "507", "508", "509", "510",
        "601", "602", "603", "604", "605", "606", "607", "608", "609", "610", "611",
        "701", "702", "703", "704", "705", "706",
        "801", "802", "803", "804", "805", "806", "807", "808", "809", "810",
    ];

    public static bool IsKnown(string code) => Codes.Contains(code);

    /// <summary>The English name, for the caller to translate.</summary>
    public static string Name(string code) => code switch
    {
        "101" => "Bartenders",
        "102" => "Wait Staff",
        "103" => "Food or Beverage Servers, Nonrestaurant",
        "104" => "Dining Room and Cafeteria Attendants and Bartender Helpers",
        "105" => "Chefs and Cooks",
        "106" => "Food Preparation Workers",
        "107" => "Fast Food and Counter Workers",
        "108" => "Dishwashers",
        "109" => "Host Staff, Restaurant, Lounge, and Coffee Shop",
        "110" => "Bakers",
        "201" => "Gambling Dealers",
        "202" => "Gambling Change Persons and Booth Cashiers",
        "203" => "Gambling Cage Workers",
        "204" => "Gambling and Sports Book Writers and Runners",
        "205" => "Dancers",
        "206" => "Musicians and Singers",
        "207" => "Disc Jockeys, Except Radio",
        "208" => "Entertainers and Performers",
        "209" => "Digital Content Creators",
        "210" => "Ushers, Lobby Attendants, and Ticket Takers",
        "211" => "Locker Room, Coatroom, and Dressing Room Attendants",
        "301" => "Baggage Porters and Bellhops",
        "302" => "Concierges",
        "303" => "Hotel, Motel, and Resort Desk Clerks",
        "304" => "Maids and Housekeeping Cleaners",
        "401" => "Home Maintenance and Repair Workers",
        "402" => "Home Landscaping and Groundskeeping Workers",
        "403" => "Home Electricians",
        "404" => "Home Plumbers",
        "405" => "Home Heating and Air Conditioning Mechanics and Installers",
        "406" => "Home Appliance Installers and Repairers",
        "407" => "Home Cleaning Service Workers",
        "408" => "Locksmiths",
        "409" => "Roadside Assistance Workers",
        "501" => "Personal Care and Service Workers",
        "502" => "Private Event Planners",
        "503" => "Private Event and Portrait Photographers",
        "504" => "Private Event Videographers",
        "505" => "Event Officiants",
        "506" => "Pet and Show Animal Caretakers",
        "507" => "Tutors",
        "508" => "Nannies and Babysitters",
        "509" => "Visual Artists",
        "510" => "Floral Designers",
        "601" => "Skincare Specialists",
        "602" => "Massage Therapists",
        "603" => "Barbers, Hairdressers, Hairstylists, and Cosmetologists",
        "604" => "Shampooers",
        "605" => "Manicurists and Pedicurists",
        "606" => "Eyebrow and Eyelash Technicians",
        "607" => "Makeup Artists",
        "608" => "Exercise Trainers and Group Fitness Instructors",
        "609" => "Tattoo Artists and Piercers",
        "610" => "Tailors",
        "611" => "Shoe and Leather Workers and Repairers",
        "701" => "Golf Caddies",
        "702" => "Self-Enrichment Teachers",
        "703" => "Recreational and Tour Pilots",
        "704" => "Tour Guides",
        "705" => "Travel Guides",
        "706" => "Sports and Recreation Instructors",
        "801" => "Parking and Valet Attendants",
        "802" => "Taxi and Rideshare Drivers and Chauffeurs",
        "803" => "Shuttle Drivers",
        "804" => "Goods Delivery People",
        "805" => "Personal Vehicle and Equipment Cleaners",
        "806" => "Private and Charter Bus Drivers",
        "807" => "Water Taxi Operators and Charter Boat Workers",
        "808" => "Rickshaw, Pedicab, and Carriage Drivers",
        "809" => "Home Movers",
        "810" => "Gas Pump Attendant",
        _ => "Not on the Treasury list",
    };
}
