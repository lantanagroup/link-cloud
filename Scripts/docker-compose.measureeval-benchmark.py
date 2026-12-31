"""Evaluates the same patients with MeasureEval and MeasureEvalFirely in the local Docker Compose stack.

Each round starts both services anew with equal limits, sends warm-up patients, and then requests the reports of both
facilities at the same moment. It saves the evaluation measurements, the .mr files and the memory use of each round.
The two services swap cores after every round. See dev-docs/measureeval-side-by-side.md.

The patients file is JSON: {"warmup": ["id"], "groups": {"small": ["id"]}}. The patients must be on the FHIR server that
both facilities use, and the facilities must be on different partitions.
"""
import argparse
import base64
import concurrent.futures
import email.utils
import hashlib
import hmac
import json
import os
import pathlib
import re
import subprocess
import sys
import time
import urllib.parse
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
MEASURE = "NHSNAcuteCareHospitalMonthlyInitialPopulation"
COMPOSE = ["docker", "compose", "-f", "docker-compose.yml", "-f", "docker-compose.measureeval-side-by-side.yml",
           "-f", "docker-compose.measureeval-benchmark.yml"]
JAVA, FIRELY = "link-measureeval", "link-measureeval-firely"
MARKER = "EVALUATION_MEASUREMENT "
KAFKA = "--bootstrap-server localhost:9092 --command-config /etc/kafka-client.properties"


def run(*command, env=None, check=True):
    result = subprocess.run(command, cwd=ROOT, env={**os.environ, **(env or {})}, capture_output=True, encoding="utf-8",
                            errors="replace")
    if check and result.returncode:
        sys.exit(f"{' '.join(command[:4])} failed:\n{result.stderr[-2000:]}")
    return result.stdout + result.stderr


def partition(facility_id):
    """The partition of a two-partition topic that Kafka's Java client and Normalization choose for a key."""
    data, mask = facility_id.encode(), 0xFFFFFFFF
    value = 0x9747B28C ^ len(data)
    whole = len(data) // 4 * 4
    for index in range(0, whole, 4):
        part = int.from_bytes(data[index:index + 4], "little") * 0x5BD1E995 & mask
        part = (part ^ part >> 24) * 0x5BD1E995 & mask
        value = value * 0x5BD1E995 & mask ^ part
    if len(data) > whole:
        value = (value ^ int.from_bytes(data[whole:], "little")) * 0x5BD1E995 & mask
    value = (value ^ value >> 13) * 0x5BD1E995 & mask
    return ((value ^ value >> 15) & 0x7FFFFFFF) % 2


def request_report(facility_id, patient_ids):
    body = {"bypassSubmission": False, "startDate": "2023-01-01T00:00:00Z", "endDate": "2023-12-31T23:59:59Z",
            "reportTypes": [MEASURE], "patientIds": patient_ids}
    request = urllib.request.Request(f"http://localhost:8074/api/facility/{facility_id}/AdHocReport",
                                     json.dumps(body).encode(), {"Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=60) as response:
        return json.load(response)["reportId"]


def request_reports(facilities, patient_ids):
    with concurrent.futures.ThreadPoolExecutor() as pool:
        return dict(zip(facilities, pool.map(lambda facility: request_report(facility, patient_ids), facilities)))


def read_records(container):
    """The container's measurements, with the time at which each was logged."""
    lines = run("docker", "logs", "--timestamps", container).splitlines()
    return [{**json.loads(line.split(MARKER, 1)[1]), "loggedAt": line.split(" ", 1)[0]} for line in lines if MARKER + "{" in line]


def wait_for_records(expected, timeout):
    """Every patient is evaluated twice. Returns the records of both containers."""
    deadline, shown = time.monotonic() + timeout, None
    while True:
        records = {container: read_records(container) for container in (JAVA, FIRELY)}
        counts = [len(found) for found in records.values()]
        if counts != shown:
            print(f"  {time.strftime('%H:%M:%S')} evaluations: Java {counts[0]}, Firely {counts[1]} of {expected}", flush=True)
            shown = counts
        if min(counts) >= expected:
            return records
        if time.monotonic() > deadline:
            sys.exit("Timed out waiting for the evaluations.")
        time.sleep(4)


def read_failed_messages():
    """The end offsets of the retry and error topics. They grow when a message fails."""
    out = run("docker", "exec", "kafka-broker", "sh", "-c", f"kafka-get-offsets.sh {KAFKA} --topic '.*-(Error|Retry)'")
    return {line.rsplit(":", 1)[0]: int(line.rsplit(":", 1)[1]) for line in out.split() if re.fullmatch(r"\S+:\d+:\d+", line)}


def read_memory():
    def peak(container):
        return int(run("docker", "exec", container, "cat", "/sys/fs/cgroup/memory.peak"))

    peaks = {container: peak(container) for container in (JAVA, FIRELY)}  # before the collections below
    with urllib.request.urlopen("http://localhost:8077/api/measureeval-firely/heap", timeout=60) as response:
        firely = json.load(response)["usedBytes"]
    # The service's image has no jcmd. One in another container needs the same process namespace, user and /tmp.
    jcmd = run("docker", "run", "--rm", f"--pid=container:{JAVA}", "--volumes-from", JAVA, "--user", "1001",
               "--entrypoint", "sh", "maven:3-eclipse-temurin-17", "-c", "jcmd 1 GC.run && jcmd 1 GC.heap_info")
    used = re.search(r"garbage-first heap\s+total \d+K, used (\d+)K", jcmd)
    return {"peakContainerBytes": peaks, "heapAfterCollectionBytes": {JAVA: int(used[1]) * 1024 if used else None, FIRELY: firely}}


def read_blob(connection, path):
    account = re.search(r"AccountName=([^;]+)", connection)[1]
    key = base64.b64decode(re.search(r"AccountKey=([^;]+)", connection)[1])
    date, quoted = email.utils.formatdate(usegmt=True), urllib.parse.quote(path)
    text = "GET" + "\n" * 12 + f"x-ms-date:{date}\nx-ms-version:2021-08-06\n/{account}/{account}/{quoted}"
    signature = base64.b64encode(hmac.new(key, text.encode(), hashlib.sha256).digest()).decode()
    headers = {"x-ms-date": date, "x-ms-version": "2021-08-06", "Authorization": f"SharedKey {account}:{signature}"}
    with urllib.request.urlopen(urllib.request.Request(f"http://localhost:10000/{account}/{quoted}", headers=headers), timeout=30) as response:
        return response.read()


def save_payloads(facility_id, report_id, patient_ids, target):
    environment = run("docker", "inspect", JAVA, "--format", "{{range .Config.Env}}{{println .}}{{end}}")
    connection = re.search(r"^internal-blob-storage\.connection-string=(.*)$", environment, re.M)[1]
    container = re.search(r"^internal-blob-storage\.blob-container-name=(.*)$", environment, re.M)[1]
    with urllib.request.urlopen(f"http://localhost:8072/api/schedules/{report_id}", timeout=30) as response:
        folder = json.load(response)["payloadRootUri"].split(f"/{container}/", 1)[1]
    target.mkdir(parents=True, exist_ok=True)
    for patient_id in patient_ids:
        (target / f"{patient_id}.mr").write_bytes(read_blob(connection, f"{container}/{folder}/patient-{patient_id}-{MEASURE}.mr"))


def limit_busy_containers(cpus):
    """Keeps the containers with the most work off the cores of the two services. The databases and Kafka are left alone:
    SQL Server aborted minutes after its cores were changed while it was running."""
    run("docker", "update", "--cpuset-cpus", cpus, "link-validation", "fhir-server")


def run_round(number, args, patients, measured):
    folder = args.out / f"round-{number}"
    folder.mkdir(parents=True, exist_ok=True)
    cpus = args.service_cpus if number % 2 else args.service_cpus[::-1]
    print(f"Round {number}: Java on cores {cpus[0]}, Firely on {cpus[1]}", flush=True)
    warmup = patients["warmup"]
    env = {"BENCHMARK_JAVA_CPUS": cpus[0], "BENCHMARK_FIRELY_CPUS": cpus[1], "EVALUATION_MEASUREMENT": "true",
           "EVALUATION_MEASUREMENT_RUN": f"{args.out.name}-{number}", "EVALUATION_MEASUREMENT_WARMUP": str(2 * len(warmup))}
    run(*COMPOSE, "up", "-d", "--no-deps", "--force-recreate", "--wait", "measureeval", "measureeval-firely", env=env)
    failed_before = read_failed_messages()
    facilities = (args.java_facility, args.firely_facility)
    if warmup:
        request_reports(facilities, warmup)
        wait_for_records(2 * len(warmup), args.timeout)
    started = time.time()
    reports = request_reports(facilities, measured)
    records = wait_for_records(2 * (len(warmup) + len(measured)), args.timeout)
    elapsed = time.time() - started
    time.sleep(5)  # the last .mr file is written after its record
    memory = read_memory()
    for facility_id, name in zip(facilities, ("java", "firely")):
        save_payloads(facility_id, reports[facility_id], measured, folder / name)
    failed = {topic: count - failed_before.get(topic, 0) for topic, count in read_failed_messages().items()
              if count != failed_before.get(topic, 0)}
    (folder / "records.json").write_text(json.dumps([record for found in records.values() for record in found], indent=1))
    (folder / "round.json").write_text(json.dumps(
        {"cpus": {JAVA: cpus[0], FIRELY: cpus[1]}, "reports": reports, "secondsForReports": round(elapsed),
         "failedMessages": failed, **memory}, indent=1))
    print(f"  {elapsed:.0f} s for the measured patients, failed messages: {failed or 'none'}, memory: {memory}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--java-facility", required=True)
    parser.add_argument("--firely-facility", required=True)
    parser.add_argument("--patients", required=True, type=pathlib.Path)
    parser.add_argument("--out", required=True, type=pathlib.Path)
    parser.add_argument("--rounds", type=int, nargs="+", default=[1, 2, 3], help="the numbers of the rounds to run")
    parser.add_argument("--service-cpus", nargs=2, default=["12-15", "16-19"], help="the cores of the two services")
    parser.add_argument("--other-cpus", default="0-11", help="the cores of Validation and the FHIR server during the run")
    parser.add_argument("--timeout", type=int, default=600, help="seconds to wait for each group of evaluations")
    args = parser.parse_args()
    if (partition(args.java_facility), partition(args.firely_facility)) != (0, 1):
        sys.exit("The Java facility must be on partition 0 and the Firely facility on partition 1.")

    patients = json.loads(args.patients.read_text())
    measured = [patient for group in patients["groups"].values() for patient in group]
    args.out = args.out.resolve()
    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "patients.json").write_text(json.dumps(patients, indent=1))
    all_cpus = f"0-{int(run('docker', 'info', '--format', '{{.NCPU}}')) - 1}"
    limit_busy_containers(args.other_cpus)
    try:
        for number in args.rounds:
            run_round(number, args, patients, measured)
    finally:
        limit_busy_containers(all_cpus)


if __name__ == "__main__":
    main()
