import AppIntents
import SwiftUI
import UIKit
import WidgetKit

@main
struct ArgoBooksWidgets: WidgetBundle {
    var body: some Widget {
        GlanceWidget()
        QuickActionsWidget()
        if #available(iOS 18.0, *) {
            ScanControl()
        }
    }
}

enum Links {
    static let home = URL(string: "argobooks://home")!
    static let scan = URL(string: "argobooks://capture/scan")!
    static let expense = URL(string: "argobooks://transaction/new?kind=expense")!
    static let revenue = URL(string: "argobooks://transaction/new?kind=revenue")!
    static let invoice = URL(string: "argobooks://invoice/new")!
}

enum Palette {
    static let primary = Color(light: 0x0F172A, dark: 0xF1F5F9)
    static let secondary = Color(light: 0x475569, dark: 0xCBD5E1)
    static let tertiary = Color(light: 0x5E6E82, dark: 0x94A3B8)
    static let moneyIn = Color(light: 0x047857, dark: 0x34D399)
    static let tileBackground = Color(light: 0xDBEAFE, dark: 0x3B82F6, darkAlpha: 0.18)
    static let tileForeground = Color(light: 0x1E40AF, dark: 0xBFDBFE)
}

extension Color {
    init(light: UInt32, dark: UInt32, darkAlpha: CGFloat = 1) {
        self.init(uiColor: UIColor { traits in
            traits.userInterfaceStyle == .dark ? UIColor(rgb: dark, alpha: darkAlpha) : UIColor(rgb: light, alpha: 1)
        })
    }
}

extension UIColor {
    convenience init(rgb: UInt32, alpha: CGFloat) {
        self.init(red: CGFloat((rgb >> 16) & 0xFF) / 255, green: CGFloat((rgb >> 8) & 0xFF) / 255,
                  blue: CGFloat(rgb & 0xFF) / 255, alpha: alpha)
    }
}

// MARK: - Summary widget

struct SummaryEntry: TimelineEntry {
    let date: Date
    let summary: Summary
}

struct SummaryProvider: TimelineProvider {
    func placeholder(in context: Context) -> SummaryEntry {
        SummaryEntry(date: .now, summary: .sample)
    }

    func getSnapshot(in context: Context, completion: @escaping (SummaryEntry) -> Void) {
        completion(SummaryEntry(date: .now, summary: context.isPreview ? .sample : .read()))
    }

    // The app asks for a redraw whenever the figures change; the half-hourly one keeps the "Updated" time honest.
    func getTimeline(in context: Context, completion: @escaping (Timeline<SummaryEntry>) -> Void) {
        let now = Date()
        completion(Timeline(entries: [SummaryEntry(date: now, summary: .read())], policy: .after(now.addingTimeInterval(30 * 60))))
    }
}

struct GlanceWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "com.argorobots.argobooks.glance", provider: SummaryProvider()) { entry in
            GlanceView(summary: entry.summary)
        }
        .configurationDisplayName("Argo Books summary")
        .description("What customers owe you and the money in this month, from the books on this phone.")
        .supportedFamilies([.systemSmall, .systemMedium])
    }
}

struct GlanceView: View {
    let summary: Summary
    @Environment(\.widgetFamily) private var family

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Image("BooksMark")
                    .resizable()
                    .frame(width: 18, height: 18)
                Text(summary.company ?? "Argo Books")
                    .font(.subheadline.weight(.medium))
                    .foregroundStyle(Palette.primary)
                    .lineLimit(1)
                Spacer(minLength: 4)
                if family != .systemSmall, let updated = summary.updatedText {
                    Text(updated)
                        .font(.caption)
                        .foregroundStyle(Palette.tertiary)
                        .lineLimit(1)
                }
            }
            if let message = summary.message {
                Spacer(minLength: 0)
                Text(message)
                    .font(.subheadline)
                    .foregroundStyle(Palette.secondary)
                    .minimumScaleFactor(0.8)
                Spacer(minLength: 0)
            } else if family == .systemSmall {
                Spacer(minLength: 0)
                Figure(label: "Owed to you", amount: summary.owed, note: nil, color: Palette.primary, compact: true)
                Figure(label: "Money in this month", amount: summary.moneyIn, note: nil, color: Palette.moneyIn, compact: true)
            } else {
                Spacer(minLength: 0)
                HStack(alignment: .top, spacing: 12) {
                    Figure(label: "Owed to you", amount: summary.owed, note: summary.owedNote, color: Palette.primary, compact: false)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    Figure(label: "Money in this month", amount: summary.moneyIn, note: summary.moneyInNote, color: Palette.moneyIn, compact: false)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                Spacer(minLength: 0)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .containerBackground(for: .widget) { Color("WidgetBackground") }
        .widgetURL(Links.home)
    }
}

struct Figure: View {
    let label: String
    let amount: String?
    let note: String?
    let color: Color
    let compact: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label)
                .font(compact ? .caption : .footnote)
                .foregroundStyle(Palette.secondary)
                .lineLimit(1)
            Text(amount ?? "")
                .font((compact ? Font.headline : Font.title2).weight(.semibold))
                .foregroundStyle(color)
                .lineLimit(1)
                .minimumScaleFactor(0.6)
            if let note {
                Text(note)
                    .font(.caption)
                    .foregroundStyle(Palette.tertiary)
                    .lineLimit(1)
            }
        }
    }
}

// MARK: - Quick actions widget

struct ActionsEntry: TimelineEntry {
    let date: Date
}

struct ActionsProvider: TimelineProvider {
    func placeholder(in context: Context) -> ActionsEntry { ActionsEntry(date: .now) }

    func getSnapshot(in context: Context, completion: @escaping (ActionsEntry) -> Void) {
        completion(ActionsEntry(date: .now))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<ActionsEntry>) -> Void) {
        completion(Timeline(entries: [ActionsEntry(date: .now)], policy: .never))
    }
}

struct QuickActionsWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "com.argorobots.argobooks.actions", provider: ActionsProvider()) { _ in
            QuickActionsView()
        }
        .configurationDisplayName("Argo Books quick actions")
        .description("Scan a receipt, add an expense or revenue, or start an invoice.")
        .supportedFamilies([.systemMedium])
    }
}

struct QuickActionsView: View {
    var body: some View {
        HStack(spacing: 10) {
            ActionTile(title: "Scan", symbol: "doc.viewfinder", link: Links.scan)
            ActionTile(title: "Expense", symbol: "minus.circle", link: Links.expense)
            ActionTile(title: "Revenue", symbol: "plus.circle", link: Links.revenue)
            ActionTile(title: "Invoice", symbol: "doc.text", link: Links.invoice)
        }
        .containerBackground(for: .widget) { Color("WidgetBackground") }
    }
}

struct ActionTile: View {
    let title: String
    let symbol: String
    let link: URL

    var body: some View {
        Link(destination: link) {
            VStack(spacing: 6) {
                Image(systemName: symbol)
                    .font(.title2)
                    .foregroundStyle(Palette.tileForeground)
                    .frame(maxWidth: .infinity, minHeight: 52)
                    .background(Palette.tileBackground, in: RoundedRectangle(cornerRadius: 14, style: .continuous))
                Text(title)
                    .font(.caption)
                    .foregroundStyle(Palette.primary)
                    .lineLimit(1)
            }
        }
    }
}

// MARK: - Control Center

@available(iOS 18.0, *)
struct ScanControl: ControlWidget {
    var body: some ControlWidgetConfiguration {
        StaticControlConfiguration(kind: "com.argorobots.argobooks.scan") {
            ControlWidgetButton(action: OpenScannerIntent()) {
                Label("Scan receipt", systemImage: "doc.viewfinder")
            }
        }
        .displayName("Scan receipt")
        .description("Opens Argo Books on the receipt scanner.")
    }
}

/// Opens the app on the scanner; a locked iPhone asks for Face ID or the passcode first, so the books never open over the lock screen.
@available(iOS 18.0, *)
struct OpenScannerIntent: AppIntent {
    static let title: LocalizedStringResource = "Scan receipt"
    static let description = IntentDescription("Opens Argo Books on the receipt scanner.")
    static let openAppWhenRun = true

    func perform() async throws -> some IntentResult & OpensIntent {
        .result(opensIntent: OpenURLIntent(Links.scan))
    }
}
