import Foundation

/// The figures the app writes for the widgets, already worded, so the widgets never open the encrypted books.
struct Summary: Decodable {
    static let appGroup = "group.com.argorobots.argobooks"

    var paired: Bool
    var company: String?
    var owed: String?
    var owedNote: String?
    var moneyIn: String?
    var moneyInNote: String?
    var updatedAtUtc: String?

    enum CodingKeys: String, CodingKey {
        case paired = "Paired"
        case company = "Company"
        case owed = "Owed"
        case owedNote = "OwedNote"
        case moneyIn = "MoneyIn"
        case moneyInNote = "MoneyInNote"
        case updatedAtUtc = "UpdatedAtUtc"
    }

    static let notPaired = Summary(paired: false)

    /// What the widget gallery shows before the widget is added.
    static let sample = Summary(paired: true, company: "Sample Company", owed: "$4,210.00", owedNote: "3 invoices",
                                moneyIn: "+$12,940.00", moneyInNote: "December", updatedAtUtc: nil)

    static func read() -> Summary {
        guard let folder = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: appGroup),
              let data = try? Data(contentsOf: folder.appendingPathComponent("widgets/summary.json")),
              let summary = try? JSONDecoder().decode(Summary.self, from: data) else {
            return .notPaired
        }
        return summary
    }

    /// The message shown in place of the figures, or nil when there are figures to show.
    var message: String? {
        if !paired {
            return "Open Argo Books and pair it with your computer to see your books here."
        }
        if owed == nil {
            return "Your books are on their way from your computer."
        }
        return nil
    }

    /// The same words as the app's sync chip: the time for today, otherwise the date.
    var updatedText: String? {
        guard let date = Summary.parse(updatedAtUtc) else { return nil }
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        if Calendar.current.isDateInToday(date) {
            let uses24Hour = !(DateFormatter.dateFormat(fromTemplate: "j", options: 0, locale: .current) ?? "").contains("a")
            formatter.dateFormat = uses24Hour ? "H:mm" : "h:mm"
        } else {
            formatter.dateFormat = "MMM d"
        }
        return "Updated " + formatter.string(from: date)
    }

    // The app writes .NET dates, which may carry seven decimal places or no time zone; both mean UTC here.
    static func parse(_ text: String?) -> Date? {
        guard var value = text, !value.isEmpty else { return nil }
        if let dot = value.firstIndex(of: ".") {
            let rest = value[dot...].drop(while: { $0 == "." || $0.isNumber })
            value = String(value[..<dot]) + rest
        }
        let time = value.split(separator: "T").last ?? ""
        if !time.contains("Z") && !time.contains("+") && !time.contains("-") {
            value += "Z"
        }
        return ISO8601DateFormatter().date(from: value)
    }
}
