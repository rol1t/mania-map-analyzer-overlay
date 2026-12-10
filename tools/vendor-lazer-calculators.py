"""Extract the offline calculator dependency tree from a verified upstream release."""
import hashlib
import io
import json
import posixpath
import re
import sys
import zipfile
from pathlib import Path

archive = Path(sys.argv[1]).read_bytes()
if hashlib.sha256(archive).hexdigest() != "856c131f94196d4b2ab568898fcecd18d942f1834a69022c11c1f2d6111ed833":
    raise SystemExit("Expected ManiaMapAnalyser-by-Leo_Black-v3.0.3.zip")

destination = Path(__file__).resolve().parents[1] / "assets/analyzer-engines/mania-map-analyser/vendor"
pending = ["js/ett/calc.js", "js/estimator/sunnyEstimator.js",
           "js/ett/versions/minaclac-72.3.wasm", "js/ett/versions/minaclac-74.0.wasm"]
copied = set()
with zipfile.ZipFile(io.BytesIO(archive)) as package:
    while pending:
        name = pending.pop()
        if name in copied:
            continue
        copied.add(name)
        data = package.read(name)
        target = destination / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        if name.endswith(".js"):
            for link in re.findall(rb"""(?:from\s*|import\s*)["'](\.[^"']+\.js)["']""", data):
                pending.append(posixpath.normpath(posixpath.join(posixpath.dirname(name), link.decode())))
    registry = package.read("js/ett/versions/index.js").decode()
    def version(symbol):
        return re.search(rf'export const {symbol} = "([^"]+)";', registry)[1]

    versions = {
        "ManiaMapAnalyser": "3.0.3",
        "MinaCalc4K": version("DEFAULT_ETTERNA_VERSION"),
        "MinaCalcOther": version("NON_4K_ETTERNA_FALLBACK_VERSION"),
        "MinaCalcProfile4K": "0.75.0",
    }
    (destination / "versions.json").write_text(json.dumps(versions, indent=2) + "\n", encoding="utf-8")
print(f"Copied {len(copied)} calculator files and their versions.")
