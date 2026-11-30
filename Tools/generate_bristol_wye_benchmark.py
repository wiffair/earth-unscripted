"""Regenerate the Bristol–Wye horizontal benchmark from an OSRM response.

No network request is made unless --fetch is supplied. The stored public route
request is in Docs/BRISTOL_WYE_BENCHMARK_SOURCE.json. Keep downloaded response
JSON outside Git; only the bounded steering fixture and provenance are tracked.
"""
import argparse
import hashlib
import json
import math
import time
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PROVENANCE = ROOT / "Docs/BRISTOL_WYE_BENCHMARK_SOURCE.json"
RESOURCES = ROOT / "Unity/Assets/EarthUnscripted/Resources/Benchmarks"


def generate(response_bytes, provenance, seed_template):
    response = json.loads(response_bytes)
    if response.get("code") != "Ok" or len(response.get("routes", [])) != 1:
        raise ValueError("One successful mapped route is required")
    route = response["routes"][0]
    coordinates = route["geometry"]["coordinates"]
    if not 1000 <= len(coordinates) <= 20000:
        raise ValueError("Unexpected benchmark route point budget")
    latitude, longitude = seed_template["latitude"], seed_template["longitude"]
    scale = 111319.4908
    points = [dict(x=round((p[0]-longitude)*scale*math.cos(math.radians(latitude)), 4),
                   y=0, z=round((p[1]-latitude)*scale, 4)) for p in coordinates]
    stations = [0.]
    for a, b in zip(points, points[1:]):
        stations.append(stations[-1]+math.hypot(a["x"]-b["x"], a["z"]-b["z"]))
    if not 75000 < stations[-1] < 85000:
        raise ValueError("Review a changed route outside the expected75–85km range")
    requested = provenance["requestedWaypoints"]
    if len(requested) != 15 or len(response["waypoints"]) != 15:
        raise ValueError("All fifteen requested route checkpoints are required")
    checkpoints, last = [], 0
    for spec, waypoint in zip(requested, response["waypoints"]):
        x = (waypoint["location"][0]-longitude)*scale*math.cos(math.radians(latitude))
        z = (waypoint["location"][1]-latitude)*scale
        index = min(range(last, len(points)), key=lambda i: (points[i]["x"]-x)**2+(points[i]["z"]-z)**2)
        if math.hypot(points[index]["x"]-x, points[index]["z"]-z) >= 3:
            raise ValueError("Unbound checkpoint: "+spec[0])
        if checkpoints and stations[index] <= checkpoints[-1]["station"]:
            raise ValueError("Checkpoint order changed: "+spec[0])
        checkpoints.append(dict(name=spec[0], station=stations[index]))
        last = index
    attribution = "© OpenStreetMap contributors; routing by OSRM"
    digest = hashlib.sha256(response_bytes).hexdigest()
    fixture = dict(schema=1, routeName="M32 J2 → Bristol → Avonmouth → M48 → Tintern → Monmouth",
                   distanceMetres=stations[-1], targetMph=120, startLatitude=latitude,
                   startLongitude=longitude, points=points, checkpoints=checkpoints,
                   attribution=attribution, dataLicence="ODbL 1.0", routingResponseSha256=digest)
    initial = [dict(p, y=24.566327) for p, station in zip(points, stations) if station <= 460]
    seed = dict(seed_template, id="download-v4-benchmark-bristol-wye", name="Bristol and Wye Valley benchmark")
    seed.update(route=initial, roads=[dict(seed_template["roads"][0], id="benchmark-bristol-steering-guide",
                                         name="M32", points=initial)], minX=points[0]["x"]-500,
                minZ=points[0]["z"]-500, width=1000, depth=1000)
    updated = dict(provenance, attribution=attribution, responseSha256=digest, checkpoints=checkpoints)
    return fixture, seed, updated


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--response", type=Path, required=True, help="Local OSRM response JSON")
    parser.add_argument("--fetch", action="store_true", help="Fetch the stored official OSRM demo request first")
    parser.add_argument("--output", type=Path, default=RESOURCES)
    args = parser.parse_args()
    provenance = json.loads(PROVENANCE.read_text())
    if args.fetch:
        url = provenance["requestUrl"]
        parsed = urllib.parse.urlsplit(url)
        if parsed.scheme != "https" or parsed.hostname != "router.project-osrm.org" or not parsed.path.startswith("/route/v1/driving/"):
            raise ValueError("Only the reviewed official public routing request is accepted")
        request = urllib.request.Request(url, headers={"User-Agent": "EarthUnscripted-BenchmarkPreparation/1.0 (+https://earthunscripted.com)"})
        with urllib.request.urlopen(request, timeout=90) as response:
            data = response.read(8*1024*1024+1)
        if len(data) > 8*1024*1024:
            raise ValueError("Routing response exceeds8MiB")
        args.response.parent.mkdir(parents=True, exist_ok=True)
        args.response.write_bytes(data)
        provenance["fetchedUnixUtc"] = time.time()
    data = args.response.read_bytes()
    template = json.loads((RESOURCES/"M4M32Start.json").read_text())
    fixture, seed, updated = generate(data, provenance, template)
    args.output.mkdir(parents=True, exist_ok=True)
    for name, payload in (("BristolWyeRoute.json", fixture), ("BristolWyeStart.json", seed)):
        (args.output/name).write_text(json.dumps(payload, separators=(",", ":"))+"\n")
    if args.output.resolve() == RESOURCES.resolve():
        PROVENANCE.write_text(json.dumps(updated, indent=2)+"\n")
    else:
        (args.output/"provenance.json").write_text(json.dumps(updated, indent=2)+"\n")
    print(f"Prepared{fixture['distanceMetres']/1000:.2f}km,{len(fixture['points'])}points,{len(fixture['checkpoints'])}checkpoints")


if __name__ == "__main__":
    main()
