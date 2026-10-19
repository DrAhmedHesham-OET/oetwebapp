import Foundation
import UIKit
import Capacitor

/// App bridge view controller — the registration point for custom app-target
/// Capacitor plugins (Main.storyboard instantiates this instead of the plain
/// CAPBridgeViewController).
///
/// Why this exists: Capacitor 7 only auto-registers plugin classes listed in the
/// generated capacitor.config.json packageClassList, which `cap sync` builds by
/// scanning *installed npm packages* — plugins living in the app target (like
/// SpeakingRecorderPlugin and PlaybackAttestationPlugin) are never discovered
/// that way. `capacitorDidLoad()` is the official Capacitor 5+ hook for
/// registering them explicitly.
class OETBridgeViewController: CAPBridgeViewController {
    override open func capacitorDidLoad() {
        bridge?.registerPluginInstance(SpeakingRecorderPlugin())
        bridge?.registerPluginInstance(PlaybackAttestationPlugin())
    }

    /// The web view is the root view and the app draws edge to edge, so whatever the web page does not
    /// cover (the status-bar and home-indicator zones, the moment before the first paint, the keyboard
    /// transition) shows this native colour. Capacitor's default is the system white/black, which showed as
    /// a band against the app's cream (light) / navy (dark) pages. Values match app/globals.css
    /// (--color-background-light) and the StatusBar colours in lib/mobile/runtime.ts.
    override open func viewDidLoad() {
        super.viewDidLoad()
        let background = UIColor { traitCollection in
            traitCollection.userInterfaceStyle == .dark
                ? UIColor(red: 7.0 / 255.0, green: 17.0 / 255.0, blue: 29.0 / 255.0, alpha: 1.0)
                : UIColor(red: 247.0 / 255.0, green: 245.0 / 255.0, blue: 239.0 / 255.0, alpha: 1.0)
        }
        view.backgroundColor = background
        webView?.backgroundColor = background
        webView?.scrollView.backgroundColor = background
    }
}
