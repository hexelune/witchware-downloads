"""A LAN session configured by Liftoff and passed to one game process."""

import mmap
from dataclasses import dataclass, field
from ipaddress import IPv4Address

from tools.native_lan.launch import addresses, check_build, make_overlay, scope, validate_key


PORT = 47015
OVERLAY = ".lan-overlay"


def validate_peer(peer):
    scope(IPv4Address(peer.strip()))


@dataclass(frozen=True)
class Session:
    role: str
    local: str
    peer: str
    key: str = field(repr=False)

    @classmethod
    def create(cls, role, peer, key):
        if role not in ("host", "join"):
            raise ValueError("Choose whether to host or join.")
        local, peer = addresses(peer.strip(), None, PORT)
        return cls(role, local, peer, validate_key(key))

    def configure(self, runtime, data, build_id, env):
        check_build(build_id[:32], self.role, check=False)
        with runtime.open("rb") as file, mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as binary:
            if binary.find(b"--check-lan") == -1:
                raise ValueError("Install the LAN test runtime before starting LAN co-op.")
        overlay = runtime.parent / OVERLAY
        make_overlay(overlay, data, self.role == "host", self.local, self.peer)
        env.update(SWR_LAN_ROLE=self.role, SWR_LAN_BIND=self.local, SWR_LAN_PEER=self.peer,
                   SWR_LAN_PORT=str(PORT), SWR_LAN_KEY=self.key, SWR_HOST_THREAD_STACK_MB="256",
                   SWR_ROMFS_EXTRA_OVERLAY=str(overlay))
