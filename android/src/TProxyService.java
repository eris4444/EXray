package hev.htproxy;

/** hev-socks5-tunnel looks for exactly this class and these methods when it is loaded. */
public final class TProxyService {
    static { System.loadLibrary("hev-socks5-tunnel"); }
    private TProxyService() { }
    public static native boolean TProxyStartService(String config, int fd);
    public static native boolean TProxyStopService();
    public static native boolean TProxyIsRunning();
    public static native long[] TProxyGetStats();
}
