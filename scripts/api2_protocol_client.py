"""Minimal Terraria protocol client used only to validate Boulder's packet events on a local test server.

It performs the shortest handshake the server accepts (packets 1, 6, 8, 12) and then sends a few
gameplay packets. It is NOT a vanilla client and does not replace manual client acceptance.

Usage: python api2_protocol_client.py <port> <release> <spawnX> <spawnY>
"""
import socket
import struct
import sys
import threading
import time

port, release, spawn_x, spawn_y = (int(a) for a in sys.argv[1:5])


def frame(packet_id, payload=b""):
    return struct.pack("<HB", len(payload) + 3, packet_id) + payload


def net_string(text):
    data = text.encode("utf-8")
    assert len(data) < 128
    return bytes([len(data)]) + data


received = {}


def drain(sock):
    buffer = b""
    while True:
        try:
            chunk = sock.recv(65536)
        except OSError:
            return
        if not chunk:
            return
        buffer += chunk
        while len(buffer) >= 3:
            length = struct.unpack_from("<H", buffer)[0]
            if length < 3 or len(buffer) < length:
                break
            packet_id = buffer[2]
            received[packet_id] = received.get(packet_id, 0) + 1
            if packet_id == 2:
                print("server disconnected us:", buffer[3:length][:80])
            buffer = buffer[length:]


sock = socket.create_connection(("127.0.0.1", port), timeout=10)
sock.settimeout(None)
threading.Thread(target=drain, args=(sock,), daemon=True).start()


def send(packet_id, payload=b"", pause=0.4):
    sock.sendall(frame(packet_id, payload))
    time.sleep(pause)


def tile_edit(action, x, y, data=0):
    return struct.pack("<BhhhB", action, x, y, data, 0)


send(1, net_string(f"Terraria{release}"), 1.0)
send(6, pause=1.0)
send(8, struct.pack("<iiB", -1, -1, 0), 3.0)
# player, spawnX, spawnY, respawnTimer, deathsPVE, deathsPVP, team, context=SpawningIntoWorld
send(12, struct.pack("<BhhihhBB", 0, -1, -1, 0, 0, 0, 0, 1), 3.0)

send(17, tile_edit(0, spawn_x, spawn_y + 2))          # break next to spawn: denied by the example rules
send(17, tile_edit(0, 650, 100))                      # break far from spawn: allowed
send(17, tile_edit(1, 700, 100, 0))                   # place dirt; the probe rewrites it to stone
send(35, struct.pack("<Bh", 0, 30000))                # impossible heal; the inspector clamps it to 500
send(45, struct.pack("<BB", 0, 2))                    # team change; the probe cancels it
send(30, struct.pack("<B?", 0, True), 1.5)            # PvP before hardmode; the example rules deny it

print("client received packet ids:", dict(sorted(received.items())))
sock.shutdown(socket.SHUT_RDWR)
sock.close()
