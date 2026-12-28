package xraycore

import (
	"net"
	"os"
	"sync/atomic"
	"testing"
	"time"
)

type counter struct{ calls atomic.Int32 }

func (c *counter) Protect(int32) bool { c.calls.Add(1); return true }

const config = `{"log":{"loglevel":"none"},
 "inbounds":[{"listen":"127.0.0.1","port":41999,"protocol":"socks","settings":{"udp":true}}],
 "outbounds":[{"protocol":"vless","settings":{"address":"127.0.0.1","port":41998,
  "id":"05a6a8cb-b2be-42fd-90b1-0fe23adb9576",
  "encryption":"mlkem768x25519plus.native.0rtt.cqOol2ghSppwE0t593ERaYSiZjCidnh45WefJSrVRE0"},
  "streamSettings":{"network":"tcp"}}]}`

func TestStartStopRestart(t *testing.T) {
	server, err := net.Listen("tcp", "127.0.0.1:41998")
	if err != nil {
		t.Fatal(err)
	}
	defer server.Close()
	protector := new(counter)
	for i := 0; i < 2; i++ { // the second Start replaces a running one
		if err := Start(config, protector); err != nil {
			t.Fatal(err)
		}
	}
	client, err := net.Dial("tcp", "127.0.0.1:41999")
	if err != nil {
		t.Fatal(err)
	}
	defer client.Close()
	// SOCKS5 hello, then CONNECT 1.1.1.1:80 and a first byte: Xray dials the server.
	client.Write([]byte{5, 1, 0})
	client.Read(make([]byte, 2))
	client.Write([]byte{5, 1, 0, 1, 1, 1, 1, 1, 0, 80})
	client.Read(make([]byte, 10))
	client.Write([]byte("x"))
	server.(*net.TCPListener).SetDeadline(time.Now().Add(5 * time.Second))
	conn, err := server.Accept()
	if err != nil {
		t.Fatal("Xray never reached its server: ", err)
	}
	conn.Close()
	if protector.calls.Load() == 0 {
		t.Fatal("the socket to the server was not protected")
	}
	Stop()
	Stop()
	if c, err := net.DialTimeout("tcp", "127.0.0.1:41999", time.Second); err == nil {
		c.Close()
		t.Fatal("still listening after Stop")
	}
}

func TestBadConfig(t *testing.T) {
	if Start(`{"outbounds":[{"protocol":"nope"}]}`, nil) == nil {
		t.Fatal("a broken config must be reported")
	}
}

// Runs a config from a file for a while: NEORAY_XRAY_CONFIG=chain.json go test -run Manual
func TestManual(t *testing.T) {
	path := os.Getenv("NEORAY_XRAY_CONFIG")
	if path == "" {
		t.Skip("no config given")
	}
	data, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	if err = Start(string(data), new(counter)); err != nil {
		t.Fatal(err)
	}
	defer Stop()
	time.Sleep(40 * time.Second)
}
