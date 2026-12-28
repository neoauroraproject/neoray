// Package xraycore runs Xray inside Neoray's libbox.aar, for the servers sing-box cannot speak to:
// VLESS encryption (mlkem768x25519plus), XHTTP, mKCP, REALITY on newer servers.
//
// It is compiled together with sing-box's libbox (build/android/build-libbox.ps1 copies it into the
// sing-box tree), because an app can hold only one Go runtime. sing-box keeps the tunnel and hands
// its traffic to Xray's SOCKS port on loopback; see XrayConfigBuilder.BuildChainHelper.
package xraycore

import (
	"errors"
	"strings"
	"sync"
	"syscall"

	"github.com/xtls/xray-core/core"
	"github.com/xtls/xray-core/infra/conf/serial"
	"github.com/xtls/xray-core/transport/internet"

	_ "github.com/xtls/xray-core/app/dispatcher"
	_ "github.com/xtls/xray-core/app/log"
	_ "github.com/xtls/xray-core/app/policy"
	_ "github.com/xtls/xray-core/app/proxyman/inbound"
	_ "github.com/xtls/xray-core/app/proxyman/outbound"

	_ "github.com/xtls/xray-core/proxy/shadowsocks"
	_ "github.com/xtls/xray-core/proxy/socks"
	_ "github.com/xtls/xray-core/proxy/trojan"
	_ "github.com/xtls/xray-core/proxy/vless/outbound"
	_ "github.com/xtls/xray-core/proxy/vmess/outbound"

	_ "github.com/xtls/xray-core/transport/internet/grpc"
	_ "github.com/xtls/xray-core/transport/internet/headers/http"
	_ "github.com/xtls/xray-core/transport/internet/headers/noop"
	_ "github.com/xtls/xray-core/transport/internet/httpupgrade"
	_ "github.com/xtls/xray-core/transport/internet/kcp"
	_ "github.com/xtls/xray-core/transport/internet/reality"
	_ "github.com/xtls/xray-core/transport/internet/splithttp"
	_ "github.com/xtls/xray-core/transport/internet/tcp"
	_ "github.com/xtls/xray-core/transport/internet/tls"
	_ "github.com/xtls/xray-core/transport/internet/udp"
	_ "github.com/xtls/xray-core/transport/internet/websocket"
)

// SocketProtector keeps a socket out of the VPN (VpnService.protect).
type SocketProtector interface {
	Protect(fd int32) bool
}

var (
	access    sync.Mutex
	instance  *core.Instance
	guard     sync.RWMutex
	protector SocketProtector
	hookOnce  sync.Once
	hookErr   error
)

// Start runs Xray with a JSON config, in place of the one that runs now. Its ports are open when it returns.
func Start(configJSON string, socketProtector SocketProtector) error {
	access.Lock()
	defer access.Unlock()
	stop()

	hookOnce.Do(func() { hookErr = internet.RegisterDialerController(protectSocket) })
	if hookErr != nil {
		return hookErr
	}
	config, err := serial.LoadJSONConfig(strings.NewReader(configJSON))
	if err != nil {
		return err
	}
	guard.Lock()
	protector = socketProtector
	guard.Unlock()
	started, err := core.New(config)
	if err != nil {
		stop()
		return err
	}
	instance = started
	if err = started.Start(); err != nil {
		stop()
		return err
	}
	return nil
}

// Stop ends Xray; nothing happens when it doesn't run.
func Stop() {
	access.Lock()
	defer access.Unlock()
	stop()
}

func stop() {
	if instance != nil {
		_ = instance.Close()
		instance = nil
	}
	guard.Lock()
	protector = nil
	guard.Unlock()
}

func protectSocket(_, _ string, conn syscall.RawConn) error {
	guard.RLock()
	current := protector
	guard.RUnlock()
	if current == nil {
		return nil
	}
	protected := false
	if err := conn.Control(func(fd uintptr) { protected = current.Protect(int32(fd)) }); err != nil {
		return err
	}
	if !protected {
		return errors.New("the VPN did not let go of a socket")
	}
	return nil
}
