"""Run smoke checks against the built portable CLI, without a logger."""
import csv
import json
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / "src/DataViewer.Cli/bin/Debug/net10.0/DataViewer.Cli.dll"
FIXTURE = ROOT / "tests/DataViewer.Core.Tests/Data/readout_sn349_G.txt"


def cli(*args):
    return subprocess.run(
        ["dotnet", str(APP), *map(str, args)], capture_output=True, text=True, check=False
    )


with TemporaryDirectory() as directory:
    work = Path(directory)
    source = work / "original.lgd"
    source.write_bytes(FIXTURE.read_bytes())
    summary = cli("inspect", source)
    assert summary.returncode == 0, summary.stderr
    recordings = json.loads(summary.stdout)["recordings"]
    assert len(recordings) == 3, summary.stdout
    assert all(r["samples"] > 0 for r in recordings), summary.stdout
    assert all(r["jumpDetected"] is False for r in recordings), summary.stdout
    assert all(r["estimatedCanopyTransitionSeconds"] is None for r in recordings), summary.stdout
    assert all(r["openingWindowPeakSeconds"] is None for r in recordings), summary.stdout

    output = work / "erste.csv"
    result = cli("export", source, 1, output)
    assert result.returncode == 0, result.stderr
    data = output.read_bytes()
    with output.open(encoding="utf-8", newline="") as stream:
        rows = list(csv.reader(line for line in stream if not line.startswith("#")))
    assert rows[0][0] == "Zeit_s", rows[:1]
    assert len(rows) - 1 == recordings[0]["samples"]
    assert cli("export", source, 1, output).returncode == 1
    assert output.read_bytes() == data

    invalid = work / "invalid.lgd"
    invalid.write_text("invalid", encoding="utf-8")
    assert cli("inspect", invalid).returncode == 1
    not_created = work / "invalid.csv"
    assert cli("export", invalid, 1, not_created).returncode == 1
    assert not not_created.exists()
    assert cli("export", source, len(recordings) + 1, not_created).returncode == 1
    assert not not_created.exists()

print("CLI smoke checks passed")
