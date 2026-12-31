"""Checks the validity of a benchmark run of docker-compose.measureeval-benchmark.py and prints the comparison as Markdown.

Argument: the output folder of the run. The exit code is 1 when a validity check fails.
"""
import collections
import json
import math
import pathlib
import statistics
import sys

JAVA, FIRELY = "MeasureEval", "MeasureEvalFirely"
PHASES = ("Initial", "Supplemental")


def read_resources(path):
    """A .mr file holds a line with 'type/id' followed by a line with the resource. The report's id differs per run."""
    lines = [line for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]
    keys = [line.strip() for line in lines[::2]]
    return sorted("MeasureReport" if key.startswith("MeasureReport/") else key for key in keys)


def p95(values):
    return sorted(values)[math.ceil(0.95 * len(values)) - 1]


def per_hundred(records):
    """Evaluation time per 100 input resources: shows whether a service was still getting faster after the warm-up."""
    return sum(r["durationMicros"] for r in records) / 1000 / sum(r["inputResources"] for r in records) * 100


def check_round(folder, measured):
    """Returns the measured records and the problems that make the round invalid."""
    records = json.loads((folder / "records.json").read_text())
    details = json.loads((folder / "round.json").read_text())
    problems = [f"messages in retry or error topics: {details['failedMessages']}"] if details["failedMessages"] else []
    found = collections.defaultdict(list)
    for record in records:
        if not record["warmup"]:
            found[record["patientId"], record["phase"], record["service"]].append(record)
    if len(found) != len(measured) * len(PHASES) * 2:
        problems.append(f"{len(found)} evaluations instead of {len(measured) * len(PHASES) * 2}")
    for key, matches in found.items():
        if len(matches) != 1:
            problems.append(f"{key} was evaluated {len(matches)} times")
        if key[0] not in measured:
            problems.append(f"{key} is a warm-up patient that was counted as measured")
        if matches[0]["initialPopulationCount"] < 1:
            problems.append(f"{key} is not in the initial population")
    for patient in measured:
        for phase in PHASES:
            java, firely = (found.get((patient, phase, service)) for service in (JAVA, FIRELY))
            if java and firely and any(java[0][name] != firely[0][name] for name in ("inputResources", "outputResources")):
                problems.append(f"{patient} {phase}: the resource counts differ")
        files = [read_resources(folder / service / f"{patient}.mr") for service in ("java", "firely")]
        if files[0] != files[1]:
            problems.append(f"{patient}: the .mr files hold different resources ({len(files[0])} and {len(files[1])})")
    times = {service: sorted(r["loggedAt"] for r in records if r["service"] == service and not r["warmup"]) for service in (JAVA, FIRELY)}
    if not all(times.values()) or max(t[0] for t in times.values()) > min(t[-1] for t in times.values()):
        problems.append("the services did not evaluate at the same time")
    return {key: matches[0] for key, matches in found.items()}, records, details, problems


def main():
    run = pathlib.Path(sys.argv[1])
    patients = json.loads((run / "patients.json").read_text())
    groups = dict(patients["groups"])
    measured = [patient for group in groups.values() for patient in group]
    rounds, valid = {}, True
    for folder in sorted(run.glob("round-*")):
        rounds[folder.name] = check_round(folder, measured)
        problems = rounds[folder.name][3]
        valid &= not problems
        print(f"- {folder.name}: {'valid' if not problems else 'INVALID: ' + '; '.join(problems[:5])}")

    print("\n| Phase | Patients | Input resources | Java ms: median / p95 / max | Firely ms: median / p95 / max | "
          "Java time / Firely time, median per patient | Java MB | Firely MB | Java MB / Firely MB |")
    print("|---|---|---|---|---|---|---|---|---|")
    for phase in PHASES:
        for name, members in [*groups.items(), ("all", measured)]:
            pairs = [(found[patient, phase, JAVA], found[patient, phase, FIRELY])
                     for found, *_ in rounds.values() for patient in members
                     if (patient, phase, JAVA) in found and (patient, phase, FIRELY) in found]
            cells = []
            for side in (0, 1):
                times = [pair[side]["durationMicros"] / 1000 for pair in pairs]
                cells.append(f"{statistics.median(times):.1f} / {p95(times):.1f} / {max(times):.1f}")
            megabytes = [statistics.median(pair[side]["allocatedBytes"] / 1e6 for pair in pairs) for side in (0, 1)]
            sizes = [pair[0]["inputResources"] for pair in pairs]
            print(f"| {phase} | {name} | {min(sizes)}-{max(sizes)} | {cells[0]} | {cells[1]} | "
                  f"{statistics.median(j['durationMicros'] / f['durationMicros'] for j, f in pairs):.1f} | "
                  f"{megabytes[0]:.1f} | {megabytes[1]:.1f} | "
                  f"{statistics.median(j['allocatedBytes'] / f['allocatedBytes'] for j, f in pairs):.1f} |")

    print("\n| Round | Service | Cores | First evaluation ms (cold) | Supplemental ms per 100 input resources, first third of the patients | last third | "
          "Total evaluation s | Peak container MB | Heap after collection MB |")
    print("|---|---|---|---|---|---|---|---|---|")
    for name, (_, records, details, _) in rounds.items():
        for service, container in ((JAVA, "link-measureeval"), (FIRELY, "link-measureeval-firely")):
            own = sorted((r for r in records if r["service"] == service), key=lambda r: r["sequence"])
            kept = [r for r in own if not r["warmup"]]
            supplemental = [r for r in kept if r["phase"] == "Supplemental"]
            third = max(1, len(supplemental) // 3)
            print(f"| {name} | {service} | {details['cpus'][container]} | {own[0]['durationMicros'] / 1000:.0f} | "
                  f"{per_hundred(supplemental[:third]):.1f} | {per_hundred(supplemental[-third:]):.1f} | "
                  f"{sum(r['durationMicros'] for r in kept) / 1e6:.1f} | {details['peakContainerBytes'][container] / 1e6:.0f} | "
                  f"{details['heapAfterCollectionBytes'][container] / 1e6:.0f} |")
    sys.exit(0 if valid else 1)


if __name__ == "__main__":
    main()
