package ir.eris.exray;

import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;

/** The only thing the interface can call. It hands every request to the C# side. */
public final class Port {
    private final ValueCallback<String> to;
    public Port(ValueCallback<String> to) { this.to = to; }
    @JavascriptInterface public void post(String request) { to.onReceiveValue(request); }
}
