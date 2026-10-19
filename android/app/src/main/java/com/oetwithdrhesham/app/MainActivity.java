package com.oetwithdrhesham.app;

import android.net.Uri;
import android.os.Bundle;
import android.webkit.WebView;

import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowCompat;
import androidx.core.view.WindowInsetsCompat;
import androidx.webkit.ScriptHandler;
import androidx.webkit.WebViewCompat;
import androidx.webkit.WebViewFeature;

import java.util.Collections;

import com.getcapacitor.BridgeActivity;
import com.getcapacitor.WebViewListener;
import com.oetwithdrhesham.app.plugins.InstallerSourcePlugin;
import com.oetwithdrhesham.app.plugins.PlaybackAttestationPlugin;
import com.oetwithdrhesham.app.plugins.SpeakingRecorderPlugin;

public class MainActivity extends BridgeActivity {
	/**
	 * Last insets the platform reported. The listener installed below only fires
	 * when the system bars change — but this app loads its page from a remote URL
	 * (capacitor.config.ts server.url), so the document that received the first
	 * push is discarded when the real page navigates in, taking the inline
	 * --safe-area-inset-* values with it. Caching the values lets us re-apply them
	 * on every page load instead of waiting for the next inset change, which is
	 * why the layout used to stay broken until the app was backgrounded.
	 */
	private Insets lastSafeAreaInsets;

	/**
	 * Document-start script that defines window.__oetSafeAreaInsets in EVERY document the WebView loads from
	 * the app origin, before any page script or first paint. evaluateJavascript only reaches the document that
	 * is current at that moment, so a cold start or a redirect painted its first frame with a 0 inset (header
	 * under the status bar, nav under the gesture bar) until onPageLoaded. The web bootstrap script
	 * (lib/runtime-signals.ts) reads this global at document start. Replaced on every inset change.
	 */
	private ScriptHandler insetsDocumentStartScript;
	private String lastDocumentStartGlobals;

	@Override
	public void onCreate(Bundle savedInstanceState) {
		// BridgeActivity.onCreate() builds the Bridge (registers plugins into
		// PluginHeaders and starts loading the WebView) as part of super.onCreate()
		// itself. registerPlugin() only appends to the Bridge.Builder's plugin
		// list, so calling it AFTER super.onCreate() is a no-op on the already-built
		// Bridge — these plugins silently never reach the JS side. Register before
		// super.onCreate(), matching iOS's OETBridgeViewController.capacitorDidLoad().
		registerPlugin(InstallerSourcePlugin.class);
		registerPlugin(SpeakingRecorderPlugin.class);
		registerPlugin(PlaybackAttestationPlugin.class);
		super.onCreate(savedInstanceState);

		// Android 15+ (API 35+; API 36 is our current compile/target SDK) force-enables edge-to-edge —
		// the WebView draws under the status bar, display cutout, and gesture/nav
		// bar. We used to opt back out of that via
		// android:windowOptOutEdgeToEdgeEnforcement, which (a) fights a platform
		// default that Google is removing in a future release and (b) was reported
		// to still let the header collide with the system status bar on some
		// large-screen/tall devices — the opt-out attribute is honored
		// inconsistently across OEM WebView/skin combinations. Instead we embrace
		// edge-to-edge everywhere and bridge the *real* live inset values into the
		// WebView ourselves, so app/globals.css's safe-area padding is always
		// correct regardless of device, status-bar height, or cutout shape.
		WindowCompat.setDecorFitsSystemWindows(getWindow(), false);
		installEdgeToEdgeInsetsBridge();
	}

	@Override
	public void onWindowFocusChanged(boolean hasFocus) {
		super.onWindowFocusChanged(hasFocus);
		if (hasFocus) {
			reapplySafeAreaInsets();
		}
	}

	/**
	 * Reads the live system-bar + display-cutout insets and pushes them into the
	 * WebView as CSS custom properties (--safe-area-inset-top/right/bottom/left),
	 * which app/globals.css consumes with an env(safe-area-inset-*) fallback. This
	 * re-runs automatically on every inset change the platform reports (rotation,
	 * multi-window resize, cutout mode change) — there is no device-specific
	 * value anywhere in this method.
	 */
	private void installEdgeToEdgeInsetsBridge() {
		WebView webView = getBridge() != null ? getBridge().getWebView() : null;
		if (webView == null) {
			return;
		}

		ViewCompat.setOnApplyWindowInsetsListener(webView, (view, windowInsets) -> {
			// systemBars() = status bar + navigation bar + caption bar (Android 15/16 desktop windowing).
			Insets bars = windowInsets.getInsets(
				WindowInsetsCompat.Type.systemBars()
					| WindowInsetsCompat.Type.displayCutout()
			);
			lastSafeAreaInsets = bars;
			// The listener callback's `view` parameter is typed as the generic
			// android.view.View (OnApplyWindowInsetsListener's signature), not
			// WebView — reuse the already-typed `webView` this listener was
			// attached to instead of casting.
			applySafeAreaInsets(webView, bars);
			// A listener REPLACES the view's own View#onApplyWindowInsets, so returning the insets unchanged
			// (as before) skipped the WebView's default handling. Run that default explicitly; it does not
			// call this listener again and it leaves the insets unconsumed for the children.
			return ViewCompat.onApplyWindowInsets(view, windowInsets);
		});

		// Re-push the cached insets once each document has loaded, so a cold launch
		// (where the first push landed on the pre-navigation document) is correct
		// on the first render. This uses Capacitor's own page-loaded callback
		// rather than replacing the WebViewClient.
		getBridge().addWebViewListener(new WebViewListener() {
			@Override
			public void onPageLoaded(WebView loadedWebView) {
				reapplySafeAreaInsets();
			}
		});

		ViewCompat.requestApplyInsets(webView);
	}

	private void reapplySafeAreaInsets() {
		WebView webView = getBridge() != null ? getBridge().getWebView() : null;
		if (webView == null) {
			return;
		}
		if (lastSafeAreaInsets == null) {
			// The listener has not fired yet (it fires on the first inset dispatch): read the current insets
			// straight from the window so a cold start is not left without values.
			WindowInsetsCompat root = ViewCompat.getRootWindowInsets(webView);
			if (root == null) {
				return;
			}
			lastSafeAreaInsets = root.getInsets(
				WindowInsetsCompat.Type.systemBars()
					| WindowInsetsCompat.Type.displayCutout()
			);
		}
		applySafeAreaInsets(webView, lastSafeAreaInsets);
	}

	/** scheme://host[:port] of the remote app (capacitor.config.ts server.url), or null. */
	private String appOrigin() {
		String serverUrl = getBridge() != null ? getBridge().getConfig().getServerUrl() : null;
		if (serverUrl == null) {
			return null;
		}
		Uri uri = Uri.parse(serverUrl);
		if (uri.getScheme() == null || uri.getAuthority() == null) {
			return null;
		}
		return uri.getScheme() + "://" + uri.getAuthority();
	}

	private void registerDocumentStartInsets(WebView webView, String globals) {
		String origin = appOrigin();
		if (origin == null || !WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
			return;
		}
		if (insetsDocumentStartScript != null && globals.equals(lastDocumentStartGlobals)) {
			// Same values as the registered script (onPageLoaded / focus re-pushes): nothing to replace.
			return;
		}
		lastDocumentStartGlobals = globals;
		try {
			if (insetsDocumentStartScript != null) {
				insetsDocumentStartScript.remove();
			}
			insetsDocumentStartScript = WebViewCompat.addDocumentStartJavaScript(
				webView,
				globals,
				Collections.singleton(origin)
			);
		} catch (RuntimeException ignored) {
			// Best effort: the onPageLoaded push and the web layer's cached/fallback values still apply.
		}
	}

	private void applySafeAreaInsets(WebView webView, Insets bars) {
		float density = getResources().getDisplayMetrics().density;
		if (density <= 0f) {
			density = 1f;
		}

		// Android insets are raw pixels; CSS px in the WebView (viewport
		// width=device-width, initial-scale=1) map 1:1 to Android dp, so divide
		// by density to convert.
		double top = bars.top / density;
		double right = bars.right / density;
		double bottom = bars.bottom / density;
		double left = bars.left / density;

		// The CSS custom properties drive app/globals.css. window.__oetSafeAreaInsets
		// mirrors them so lib/mobile/runtime.ts can re-apply the same values after
		// the React app hydrates (the inline styles above are written before the
		// remote document finishes loading on a cold launch).
		String script = String.format(
			java.util.Locale.US,
			"var d=document.documentElement;"
				+ "d.style.setProperty('--safe-area-inset-top','%.2fpx');"
				+ "d.style.setProperty('--safe-area-inset-right','%.2fpx');"
				+ "d.style.setProperty('--safe-area-inset-bottom','%.2fpx');"
				+ "d.style.setProperty('--safe-area-inset-left','%.2fpx');"
				+ "window.__oetSafeAreaInsets={top:%.2f,right:%.2f,bottom:%.2f,left:%.2f};",
			top,
			right,
			bottom,
			left,
			top,
			right,
			bottom,
			left
		);

		webView.evaluateJavascript(script, null);

		registerDocumentStartInsets(
			webView,
			String.format(
				java.util.Locale.US,
				"window.__oetSafeAreaInsets={top:%.2f,right:%.2f,bottom:%.2f,left:%.2f};",
				top,
				right,
				bottom,
				left
			)
		);
	}
}
