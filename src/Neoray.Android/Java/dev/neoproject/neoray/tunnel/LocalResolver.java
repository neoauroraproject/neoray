package dev.neoproject.neoray.tunnel;

import android.net.DnsResolver;
import android.net.Network;
import android.os.Build;
import android.os.CancellationSignal;
import android.system.ErrnoException;

import java.net.InetAddress;
import java.net.UnknownHostException;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.Executor;
import java.util.concurrent.Executors;

import io.nekohasekai.libbox.ExchangeContext;
import io.nekohasekai.libbox.Func;
import io.nekohasekai.libbox.LocalDNSTransport;

/**
 * sing-box's "local" DNS server on Android: asks the phone's own resolver on the real network (Go
 * cannot read Android's DNS settings). Adapted from sing-box-for-android (GPL-3.0), LocalResolver.
 */
final class LocalResolver implements LocalDNSTransport {
    static final LocalResolver INSTANCE = new LocalResolver();
    private static final int RCODE_NXDOMAIN = 3;
    private final Executor executor = Executors.newCachedThreadPool();

    private LocalResolver() {
    }

    @Override
    public boolean raw() {
        return Build.VERSION.SDK_INT >= 29;
    }

    @Override
    public void exchange(ExchangeContext ctx, byte[] message) throws Exception {
        if (Build.VERSION.SDK_INT < 29) throw new IllegalStateException("raw DNS needs Android 10");
        Network network = requireNetwork();
        CountDownLatch done = new CountDownLatch(1);
        Exception[] failure = new Exception[1];
        CancellationSignal signal = new CancellationSignal();
        ctx.onCancel(new Func() {
            @Override
            public void invoke() {
                signal.cancel();
                done.countDown();
            }
        });
        DnsResolver.getInstance().rawQuery(network, message, DnsResolver.FLAG_NO_RETRY, executor, signal,
                new DnsResolver.Callback<byte[]>() {
                    @Override
                    public void onAnswer(byte[] answer, int rcode) {
                        if (rcode == 0) ctx.rawSuccess(answer);
                        else ctx.errorCode(rcode);
                        done.countDown();
                    }

                    @Override
                    public void onError(DnsResolver.DnsException error) {
                        if (error.getCause() instanceof ErrnoException) {
                            ctx.errnoCode(((ErrnoException) error.getCause()).errno);
                        } else {
                            failure[0] = error;
                        }
                        done.countDown();
                    }
                });
        done.await();
        if (failure[0] != null) throw failure[0];
    }

    @Override
    public void lookup(ExchangeContext ctx, String network, String domain) throws Exception {
        Network target = requireNetwork();
        if (Build.VERSION.SDK_INT < 29) {
            try {
                InetAddress[] answer = target.getAllByName(domain);
                ctx.success(join(java.util.Arrays.asList(answer)));
            } catch (UnknownHostException e) {
                ctx.errorCode(RCODE_NXDOMAIN);
            }
            return;
        }
        CountDownLatch done = new CountDownLatch(1);
        Exception[] failure = new Exception[1];
        CancellationSignal signal = new CancellationSignal();
        ctx.onCancel(new Func() {
            @Override
            public void invoke() {
                signal.cancel();
                done.countDown();
            }
        });
        DnsResolver.Callback<List<InetAddress>> callback = new DnsResolver.Callback<List<InetAddress>>() {
            @Override
            public void onAnswer(List<InetAddress> answer, int rcode) {
                if (rcode == 0) ctx.success(join(answer));
                else ctx.errorCode(rcode);
                done.countDown();
            }

            @Override
            public void onError(DnsResolver.DnsException error) {
                if (error.getCause() instanceof ErrnoException) {
                    ctx.errnoCode(((ErrnoException) error.getCause()).errno);
                } else {
                    failure[0] = error;
                }
                done.countDown();
            }
        };
        if (network.endsWith("4")) {
            DnsResolver.getInstance().query(target, domain, DnsResolver.TYPE_A, DnsResolver.FLAG_NO_RETRY, executor, signal, callback);
        } else if (network.endsWith("6")) {
            DnsResolver.getInstance().query(target, domain, DnsResolver.TYPE_AAAA, DnsResolver.FLAG_NO_RETRY, executor, signal, callback);
        } else {
            DnsResolver.getInstance().query(target, domain, DnsResolver.FLAG_NO_RETRY, executor, signal, callback);
        }
        done.await();
        if (failure[0] != null) throw failure[0];
    }

    private static Network requireNetwork() {
        Network network = DefaultNetworkMonitor.current();
        if (network == null) throw new IllegalStateException("no default network");
        return network;
    }

    private static String join(List<InetAddress> addresses) {
        StringBuilder sb = new StringBuilder();
        for (InetAddress address : addresses) {
            if (address == null || address.getHostAddress() == null) continue;
            if (sb.length() > 0) sb.append('\n');
            sb.append(address.getHostAddress());
        }
        return sb.toString();
    }
}
