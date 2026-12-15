"""Read the launcher's existing @net stream. No addresses, messages or probes are stored."""
import re


_LINE = re.compile(
    r"@net (?:direct|relay|lan|unknown) (-1|[0-9]{1,4}) (-1|[0-9]{1,4}) "
    r"(-1|[0-9]{1,3}) (ok|unstable|waiting|lost)(?:\r?\n)?"
)


class Network:
    """One instance per session. Report an incident, its escalation and recovery once."""

    def __init__(self, emit):
        self._emit = emit
        self._state = None

    def line(self, text: str):
        if not isinstance(text, str) or not (match := _LINE.fullmatch(text)):
            return
        ping, jitter, loss = map(int, match.groups()[:3])
        if ping > 2000 or jitter > 2000 or loss > 100:
            return
        status = match[4]
        previous = self._state
        if status in ("ok", "unstable") and ping < 0:
            return
        if status == "ok":
            self._state = "ok"
            if previous not in ("unstable", "lost"):
                return
            kind = "network_recovered"
        elif status == "lost":
            # The monitor cannot distinguish every normal peer exit from a failure.
            if previous == "lost":
                return
            self._state = "lost"
            kind = "network_lost"
        else:
            # No echoes during setup is not evidence that a working link failed.
            if previous in ("unstable", "lost") or (status == "waiting" and previous is None):
                return
            self._state = "unstable"
            kind = "network_unstable"

        values = {key: n for key, n in (("ping_ms", ping), ("jitter_ms", jitter),
                                        ("loss_pct", loss)) if n >= 0}
        if status == "waiting":
            values["waiting"] = 1
        try:
            self._emit(kind, values)
        except Exception:
            pass  # An optional diagnostic sink must never stop the network monitor.
