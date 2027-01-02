import Foundation
import WidgetKit

/// Lets the app, which is written in C#, ask WidgetKit to redraw the widgets and the Control Center button.
@objc(ArgoWidgetReloader)
public final class ArgoWidgetReloader: NSObject {
    @objc public static func reloadAll() {
        WidgetCenter.shared.reloadAllTimelines()
        if #available(iOS 18.0, *) {
            ControlCenter.shared.reloadAllControls()
        }
    }
}
