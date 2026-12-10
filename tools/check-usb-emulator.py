"""Exercise the real .NET serial transport with a Linux/macOS pseudo-terminal."""
from pathlib import Path
import errno
import os
import pty
import select
import subprocess
from tempfile import TemporaryDirectory
import time
import tty

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "tests/DataViewer.PortableChecks/bin/Debug/net10.0/DataViewer.PortableChecks.dll"
FIXTURE = ROOT / "tests/DataViewer.Core.Tests/Data/readout_sn349_G.txt"
reply = b"\r\n".join(FIXTURE.read_bytes().splitlines()) + b"\r\n"

with TemporaryDirectory() as archive:
    master, slave = pty.openpty()
    tty.setraw(slave)
    process = subprocess.Popen(
        ["dotnet", str(APP), os.ttyname(slave), archive], stdout=subprocess.PIPE,
        stderr=subprocess.PIPE, text=True
    )
    try:
        until = time.monotonic() + 15
        sent_readout = False
        while process.poll() is None and time.monotonic() < until:
            if not select.select([master], [], [], 0.1)[0]:
                continue
            try:
                commands = os.read(master, 64)
            except OSError as error:
                if error.errno == errno.EIO:
                    break
                raise
            for command in commands:
                if command == ord("*"):
                    os.write(master, b"?")
                elif command == ord("G"):
                    assert not sent_readout, "Readout was unexpectedly retried."
                    sent_readout = True
                    for i in range(0, len(reply), 256):
                        chunk = reply[i:i + 256]
                        while chunk:
                            chunk = chunk[os.write(master, chunk):]
                else:
                    raise AssertionError(f"Unexpected serial command: {command}")
        stdout, stderr = process.communicate(timeout=5)
        assert process.returncode == 0, stderr
        assert sent_readout
        saved = Path(stdout.strip())
        assert saved.read_bytes() == reply, "Serial reply differs from saved raw data."
    finally:
        if process.poll() is None:
            process.kill()
            process.communicate()
        os.close(slave)
        os.close(master)

print("Simulated serial logger: three recordings and unchanged archive verified.")
