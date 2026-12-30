#!/usr/bin/env python3
"""Measures plain C#, the ordinary verified build and the verification of edits, on the same projects.

  python eng/benchmark/live.py --tool <directory with selvage.dll> [--sizes 1,10,40] [--samples 7] [--out artifacts/benchmark]

The tool has to be published ('dotnet publish src/Selvage.Cli -c Release'), because the packages carry a compiler with native code and the build output does not. The pinned
Lean has to be installed and 'proofs/' compiled. Everything happens in a temporary directory with a home of its own; the service of the user is not touched.
A missing tool, a missing rule or an unexpected verdict ends the run with an error and without a report.
"""
import argparse
import json
import os
import platform
import queue
import re
import resource
import shutil
import subprocess
import sys
import tempfile
import threading
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import projects  # noqa: E402
import report  # noqa: E402
from report import Invalid  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework><Nullable>enable</Nullable>
    <SelvageCommand>dotnet "{tool}"</SelvageCommand><SelvageLock>{root}/eng/toolchain.lock.json</SelvageLock>
    <SelvageProofs>{root}/proofs</SelvageProofs><SelvageVerifyOnBuild Condition="'$(SelvageVerifyOnBuild)' == ''">true</SelvageVerifyOnBuild></PropertyGroup>
  <ItemGroup><Reference Include="{contracts}" /></ItemGroup>
  <Import Project="{root}/pack/Selvage.Build/build/Selvage.Build.props" />
  <Import Project="{root}/pack/Selvage.Build/build/Selvage.Build.targets" />
</Project>
"""
PATIENCE = 900


def now():
    return time.monotonic() * 1000


def run(command, **options):
    done = subprocess.run(command, capture_output=True, text=True, **options)
    return done.returncode, done.stdout + done.stderr


class Workspace:
    """A project in a directory of its own, with the ways to build it."""

    def __init__(self, base, tool, contracts, name):
        self.directory = os.path.join(base, name)
        self.home = os.path.join(base, name + ".h")
        self.project = os.path.join(self.directory, "App.csproj")
        self.tool = tool
        self.environment = dict(os.environ, SELVAGE_HOME=self.home, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
        os.makedirs(self.directory)
        os.makedirs(self.home, mode=0o700)
        with open(self.project, "w", encoding="utf-8") as f:
            f.write(PROJECT.format(tool=tool, root=ROOT, contracts=contracts))
        self.config(None)

    def config(self, value):
        """selvage.config without the key, with the key, or no file at all (False)."""
        path = os.path.join(self.directory, "selvage.config")
        if value is False:
            os.path.exists(path) and os.remove(path)
        else:
            with open(path, "w", encoding="utf-8") as f:
                json.dump({} if value is None else {"liveVerification": value == "on"}, f)

    def write(self, files):
        for name, text in files.items():
            with open(os.path.join(self.directory, name), "w", encoding="utf-8") as f:
                f.write(text)

    def forget(self):
        """Nothing is known about any proof any more."""
        for path in (os.path.join(self.directory, "obj"), os.path.join(self.directory, "bin"), os.path.join(self.home, "proof-store")):
            shutil.rmtree(path, ignore_errors=True)
        known = os.path.join(self.directory, "selvage.proofs.json")
        os.path.exists(known) and os.remove(known)
        run(["dotnet", "restore", self.project], env=self.environment)

    def build(self, verified=True, expect=0):
        before = resource.getrusage(resource.RUSAGE_CHILDREN)
        start = now()
        code, text = run(["dotnet", "build", self.project, "--no-restore", "-v", "m", "-nologo", f"-p:SelvageVerifyOnBuild={'true' if verified else 'false'}"], env=self.environment, timeout=PATIENCE)
        sample = {"ms": now() - start}
        after = resource.getrusage(resource.RUSAGE_CHILDREN)
        # The compiler server and MSBuild nodes outlive the build and are not in it.
        sample["cpuMs"] = 1000 * (after.ru_utime + after.ru_stime - before.ru_utime - before.ru_stime)
        if (code != 0) != (expect != 0):
            raise Invalid(f"the build ended with {code}:\n{text[-3000:]}")
        return sample, text

    def verified(self, methods, fresh, broken=None):
        """A verified build whose every rule is accounted for."""
        sample, text = self.build(expect=0 if broken is None else 1)
        if broken is not None:
            if not re.search(rf"error SEL2001: Method \w+{broken} is refuted\. Input \(", text):
                raise Invalid(f"the broken method was not refuted:\n{text[-3000:]}")
            return sample
        if f"Selvage: {methods} rule" not in text:
            raise Invalid(f"not every rule was proven:\n{text[-3000:]}")
        count = lambda pattern: int(m.group(1)) if (m := re.search(pattern, text)) else 0  # noqa: E731
        kept = count(r"(\d+) of \d+ proofs were kept") + count(r"(\d+) of \d+ proofs were accepted by Lean before")
        report.check_reuse(methods - kept, kept, fresh, methods - fresh)
        return sample | {"freshProofs": methods - kept, "keptProofs": kept}


class Editor:
    """An editor as the protocol sees one: it sends what is typed and waits for the verdict about exactly that text."""

    def __init__(self, workspace):
        self.workspace = workspace
        self.path = os.path.join(workspace.directory, "M.cs")
        self.uri = "file://" + self.path
        self.version = 0
        self.states = queue.Queue()
        self.diagnostics = []
        self.process = subprocess.Popen(["dotnet", workspace.tool, "lsp", "--trust"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, env=workspace.environment)
        self.answers = {}
        self.ids = 0
        threading.Thread(target=self.listen, daemon=True).start()
        self.ask("initialize", {"rootUri": "file://" + workspace.directory, "capabilities": {}})
        self.tell("initialized", {})

    def listen(self):
        while line := self.process.stdout.readline():
            length = int(line.split(b":")[1])
            self.process.stdout.readline()
            message = json.loads(self.process.stdout.read(length))
            at = now()
            if message.get("method") == "selvage/status":
                self.states.put((at, message["params"]))
            elif message.get("method") == "textDocument/publishDiagnostics":
                self.diagnostics = message["params"]["diagnostics"]
            elif "id" in message and "method" not in message:
                self.answers[message["id"]].put(message.get("result"))
        self.states.put((now(), None))

    def send(self, message):
        body = json.dumps(message | {"jsonrpc": "2.0"}).encode()
        self.process.stdin.write(b"Content-Length: %d\r\n\r\n" % len(body) + body)
        self.process.stdin.flush()

    def tell(self, method, about):
        self.send({"method": method, "params": about})

    def ask(self, method, about):
        self.ids += 1
        answer = self.answers[self.ids] = queue.Queue()
        self.send({"id": self.ids, "method": method, "params": about})
        return answer.get(timeout=PATIENCE)

    def open(self, text):
        self.version += 1
        self.tell("textDocument/didOpen", {"textDocument": {"uri": self.uri, "languageId": "csharp", "version": self.version, "text": text}})

    def type(self, text):
        self.version += 1
        self.tell("textDocument/didChange", {"textDocument": {"uri": self.uri, "version": self.version}, "contentChanges": [{"text": text}]})

    def recheck(self):
        self.ask("workspace/executeCommand", {"command": "selvage.recheck"})

    def wait(self, wanted, since):
        """The time until a state that satisfies the condition. What came before the change is about an older text and skipped."""
        while True:
            at, state = self.states.get(timeout=PATIENCE)
            if state is None:
                raise Invalid("the language server ended")
            if at >= since and wanted(state):
                return at - since, state

    def verdict(self, action, methods, broken=None):
        """Acts, waits for the verdict and then until the proofs are prepared. Both are measured from the action on, the pause after typing included."""
        while not self.states.empty():
            self.states.get()
        before = status(self.workspace)
        start = now()
        action()
        self.wait(lambda s: s["state"] in ("Pending", "Checking"), start)
        shown, state = self.wait(lambda s: s["state"] not in ("Pending", "Checking"), start)
        if state["state"] != "Judged" or state["rules"] != methods or state["proven"] != methods - (broken is not None):
            raise Invalid(f"unexpected state: {state}")
        if (broken is not None) != any(d["code"] == "SEL2001" and "Input (" in d["message"] for d in self.diagnostics):
            raise Invalid(f"unexpected diagnostics: {self.diagnostics}")
        prepared, _ = self.wait(lambda s: s["state"] == "Judged" and s["prepared"] is not None, start) if state["prepared"] is None else (shown, state)
        after = status(self.workspace)
        sample = {"ms": shown, "preparedMs": prepared}
        if state["phases"]:
            times = [(p["name"], p["atMs"]) for p in state["phases"]]
            sample["phasesMs"] = report.spans(times[:-1], times[-1][1])
        return sample | (report.difference(before, after) if before else {}) | {"serviceMemoryBytes": after["memoryBytes"], "servicePeakBytes": peak(after["process"])}

    def close(self):
        self.ask("shutdown", None)
        self.tell("exit", None)
        self.process.wait(timeout=PATIENCE)


def peak(process):
    """The largest memory the service has had since its start. Only Linux tells it."""
    try:
        with open(f"/proc/{process}/status", encoding="utf-8") as f:
            return next(int(line.split()[1]) * 1024 for line in f if line.startswith("VmHWM"))
    except OSError:
        return report.UNAVAILABLE


def status(workspace):
    code, text = run(["dotnet", workspace.tool, "live", "status"], env=workspace.environment, timeout=PATIENCE)
    if code != 0:
        raise Invalid(f"the service gives no status:\n{text}")
    return json.loads(text) if text.startswith("{") else None


def stop(workspace):
    run(["dotnet", workspace.tool, "live", "stop"], env=workspace.environment, timeout=PATIENCE)


def store_bytes(workspace):
    directory = os.path.join(workspace.home, "proof-store", "v1")
    return sum(os.path.getsize(os.path.join(directory, f)) for f in os.listdir(directory)) if os.path.isdir(directory) else 0


def measure(base, tool, contracts, methods, kinds, samples, add, builds=False):
    """All scenarios for one size. Each sample of an edit writes a text that nobody has seen, so no proof of an earlier sample can help."""
    name = "mixed" if len(kinds) > 1 else "scalar"
    space = Workspace(base, tool, contracts, f"{name}{methods}")
    label = lambda text: text if name == "scalar" else f"{text} ({name})"  # noqa: E731
    middle = methods // 2
    text = lambda **change: projects.project(methods, kinds, **change)  # noqa: E731
    unseen = iter(range(10, 1_000_000))
    repeat = lambda sample, times=samples: [sample() for _ in range(times)]  # noqa: E731
    space.write(text())
    space.forget()

    space.build(verified=False)
    add(label("unchanged build"), "plain", methods, repeat(lambda: space.build(verified=False)[0]))

    def edited(verified):
        space.write(text(changed=middle, changes=next(unseen)))
        return space.verified(methods, 1) if verified else space.build(verified=False)[0]

    add(label("one edit"), "plain", methods, repeat(lambda: edited(False)))
    space.write(text())

    def first():
        space.forget()
        return space.verified(methods, methods)

    add(label("first build"), "standalone", methods, repeat(first, 1 if methods > 10 else min(samples, 3)))
    add(label("unchanged build"), "standalone", methods, repeat(lambda: space.verified(methods, 0)))
    add(label("one edit"), "standalone", methods, repeat(lambda: edited(True)))
    space.write(text())
    if builds:
        return store_bytes(space)
    space.verified(methods, 0)
    if methods >= 40 and name == "scalar":
        for setting, shown in ((False, "no selvage.config"), (None, "without the key"), ("on", "liveVerification true"), ("off", "liveVerification false")):
            space.config(setting)
            add(f"unchanged build, {shown}", "standalone", methods, repeat(lambda: space.verified(methods, 0)))
        if status(space) is not None:
            raise Invalid("a build started the service")
        space.config(None)

    # Live. The service does not run yet, and the store holds what the builds have left.
    def cold():
        stop(space)
        editor = Editor(space)
        sample = editor.verdict(lambda: editor.open(text()["M.cs"]), methods)
        editor.close()
        return sample

    add(label("open the project, service not started"), "live", methods, repeat(cold, min(samples, 3)))
    editor = Editor(space)
    editor.verdict(lambda: editor.open(text()["M.cs"]), methods)
    add(label("nothing changed"), "live", methods, repeat(lambda: editor.verdict(editor.recheck, methods)))

    def expect(sample, fresh):
        report.check_reuse(sample["freshProofs"], sample["keptProofs"], fresh, methods - fresh)
        return sample

    add(label("one edit"), "live", methods, repeat(lambda: expect(editor.verdict(lambda: editor.type(text(changed=middle, changes=next(unseen))["M.cs"]), methods), 1)))
    editor.verdict(lambda: editor.type(text()["M.cs"]), methods)

    def broken_then_repaired():
        broken = editor.verdict(lambda: editor.type(text(broken=middle)["M.cs"]), methods, broken=middle)
        return broken, expect(editor.verdict(lambda: editor.type(text()["M.cs"]), methods), 0)

    pairs = repeat(broken_then_repaired)
    add(label("break one method"), "live", methods, [b for b, _ in pairs])
    add(label("undo it"), "live", methods, [r for _, r in pairs])
    if methods >= 40 and name == "scalar":
        contract = editor.verdict(lambda: editor.type(text(contract=middle)["M.cs"]), methods)
        add("change one contract only", "live", methods, [expect(contract, 1)])
        editor.verdict(lambda: editor.type(text()["M.cs"]), methods)
        add("add a method before all others", "live", methods, [editor.verdict(lambda: editor.type(text(shifted=True)["M.cs"]), methods)], "every metadata token of the project moves")

        def invalid():
            start = now()
            editor.type(text()["M.cs"] + "}")
            elapsed, state = editor.wait(lambda s: s["state"] not in ("Pending", "Checking"), start)
            if state["state"] != "Incomplete":
                raise Invalid(f"invalid C# has the state {state}")
            editor.verdict(lambda: editor.type(text()["M.cs"]), methods)
            return {"ms": elapsed}

        add("invalid C#", "live", methods, repeat(invalid))

        def burst():
            # Twenty changes without a pause. Only the last one is verified; nothing waits between them.
            for _ in range(19):
                editor.type(text(changed=middle, changes=next(unseen))["M.cs"])
            editor.type(text(changed=middle, changes=next(unseen))["M.cs"])

        add("twenty changes without a pause", "live", methods, repeat(lambda: expect(editor.verdict(burst, methods), 1)))

        def beside():
            # The build and the editor want the same machine. Neither waits for the other.
            space.write(text(changed=middle, changes=next(unseen)))
            mine = text(changed=middle, changes=next(unseen))["M.cs"]
            editor.type(mine)
            built = space.verified(methods, 1)
            editor.verdict(editor.recheck, methods)
            return built

        add("one edit, build while the editor verifies another", "standalone", methods, repeat(beside))

    def prepared():
        change = text(changed=middle, changes=next(unseen))
        editor.verdict(lambda: editor.type(change["M.cs"]), methods)
        space.write(change)
        return space.verified(methods, 0)

    add(label("one edit, proven in the editor before"), "standalone", methods, repeat(prepared))
    if methods >= 40 and name == "scalar":
        def branch():
            # Another state of every method and back. What was proven once is found again.
            for index in (1, 0):
                files = projects.project(methods, kinds)
                if index:
                    files["M.cs"] = "\n".join(line.replace("L + 0L", "L + 5L") for line in files["M.cs"].split("\n"))
                sample = editor.verdict(lambda: editor.type(files["M.cs"]), methods)
            return expect(sample, 0)

        add("back from another branch", "live", methods, [branch()])
        editor.close()
        space.config("off")
        stop(space)
        editor = Editor(space)
        start = now()
        editor.open(text()["M.cs"])
        elapsed, state = editor.wait(lambda s: s["state"] == "Off", start)
        if status(space) is not None:
            raise Invalid("the service was started for a project that is switched off")
        add("open the project, liveVerification false", "live", methods, [{"ms": elapsed}], "no service, no Lean and no process of the project is started")
    editor.close()
    stop(space)
    return store_bytes(space)


def processor(process):
    """The processor time of a process in milliseconds. Only Linux tells it here."""
    with open(f"/proc/{process}/stat", encoding="utf-8") as f:
        user, system = f.read().rsplit(")", 1)[1].split()[11:13]
    return (int(user) + int(system)) * 1000 / os.sysconf("SC_CLK_TCK")


def rest(base, tool, contracts, methods, cycles, seconds):
    """What the service costs while nobody types, and what it keeps after the project was opened and closed again and again."""
    space = Workspace(base, tool, contracts, "rest")
    text = projects.project(methods)
    space.write(text)
    space.forget()
    space.verified(methods, methods)
    kept, service = [], None
    for _ in range(cycles):
        editor = Editor(space)
        editor.verdict(lambda e=editor: e.open(text["M.cs"]), methods)
        editor.close()
        after = status(space)
        if service not in (None, after["process"]):
            raise Invalid("the service was started anew between two editors")
        service = after["process"]
        kept.append(after["memoryBytes"])
    editor = Editor(space)
    editor.verdict(lambda: editor.open(text["M.cs"]), methods)
    before = processor(service), processor(editor.process.pid)
    time.sleep(seconds)
    after = processor(service), processor(editor.process.pid)
    editor.close()
    stop(space)
    return {"methods": methods, "seconds": seconds, "serviceCpuMs": after[0] - before[0], "languageServerCpuMs": after[1] - before[1], "memoryAfterEachCycleBytes": kept}


def environment(tool):
    with open(os.path.join(ROOT, "eng", "toolchain.lock.json"), encoding="utf-8") as f:
        lock = json.load(f)
    with open(os.path.join(ROOT, "Directory.Build.props"), encoding="utf-8") as f:
        version = re.search("<Version>(.*)</Version>", f.read()).group(1)
    elan = os.environ.get("ELAN_HOME", os.path.expanduser("~/.elan"))
    if not (shutil.which("lake") or os.path.isdir(elan)):
        raise Invalid("Lean was not found. Install it with 'selvage setup'.")
    code, lean = run(["lake", "env", "lean", "--version"], cwd=os.path.join(ROOT, "proofs"))
    if code != 0:
        raise Invalid(f"Lean does not answer:\n{lean}")
    # The library is built before anything is measured, or its minutes would be in the first build.
    start = now()
    code, built = run(["lake", "build"], cwd=os.path.join(ROOT, "proofs"))
    if code != 0:
        raise Invalid(f"the library is not built:\n{built[-3000:]}")
    library = now() - start
    cpu = platform.processor()
    if os.path.exists("/proc/cpuinfo"):
        with open("/proc/cpuinfo", encoding="utf-8") as f:
            cpu = next((line.split(":", 1)[1].strip() for line in f if line.startswith("model name")), cpu)
    memory = os.sysconf("SC_PHYS_PAGES") * os.sysconf("SC_PAGE_SIZE") if hasattr(os, "sysconf") else None
    found = {
        "revision": run(["git", "rev-parse", "HEAD"], cwd=ROOT)[1].strip(), "uncommitted": bool(run(["git", "status", "--porcelain", "src", "pack", "proofs"], cwd=ROOT)[1].strip()),
        "selvage": run(["dotnet", tool, "--version"])[1].split()[-1], "sdk": run(["dotnet", "--version"], cwd=ROOT)[1].strip(),
        "lean": lean.strip(), "os": platform.platform(), "cpu": cpu or platform.machine(), "cores": os.cpu_count(), "memoryBytes": memory, "libraryBuildMs": library,
    }
    report.check_versions(found, {"selvage": version, "sdk": lock["verifierSdk"]["version"]})
    pinned = lock["leanToolchain"].split(":v")[1]
    if f"version {pinned}" not in lean:
        raise Invalid(f"Lean {pinned} is pinned, found: {lean}")
    return found


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--tool", required=True)
    parser.add_argument("--sizes", default="1,10,40,100,500")
    parser.add_argument("--samples", type=int, default=7)
    parser.add_argument("--builds", action="store_true", help="only the builds, for a version without the service")
    parser.add_argument("--rest", action="store_true", help="only the costs while nobody types, written to rest.json (Linux)")
    parser.add_argument("--out", default=os.path.join(ROOT, "artifacts", "benchmark"))
    options = parser.parse_args()
    tool = os.path.join(os.path.abspath(options.tool), "selvage.dll")
    contracts = os.path.join(ROOT, "artifacts", "bin", "Selvage.Contracts", "release", "Selvage.Contracts.dll")
    for needed in (tool, contracts):
        if not os.path.isfile(needed):
            raise Invalid(f"'{needed}' was not found. Build and publish first.")
    found, scenarios = environment(tool), []
    if options.rest:
        with tempfile.TemporaryDirectory(prefix="sb") as base:
            measured = rest(base, tool, contracts, 40, 10, 60)
        os.makedirs(options.out, exist_ok=True)
        with open(os.path.join(options.out, "rest.json"), "w", encoding="utf-8") as f:
            json.dump({"environment": found, "rest": measured}, f, indent=1)
        print(json.dumps(measured))
        return

    def add(name, mode, methods, taken, note=None):
        entry = report.scenario(name, mode, methods, taken, note)
        scenarios.append(entry)
        print(f"{methods:4} {mode:10} {entry['medianMs']:8.0f} ms  p95 {entry['p95Ms']:8.0f} ms  {name}", flush=True)

    # A short name: the path of a socket has little room.
    with tempfile.TemporaryDirectory(prefix="sb") as base:
        for size in map(int, options.sizes.split(",")):
            store = measure(base, tool, contracts, size, ("scalar",), options.samples, add, options.builds)
            print(f"{size:4} proof store: {store} bytes", flush=True)
            found.setdefault("storeBytes", {})[str(size)] = store
        measure(base, tool, contracts, 40, projects.KINDS, options.samples, add, options.builds)

    document = report.report(found, scenarios)
    os.makedirs(options.out, exist_ok=True)
    with open(os.path.join(options.out, "live.json"), "w", encoding="utf-8") as f:
        json.dump(document, f, indent=1)
    with open(os.path.join(options.out, "live.md"), "w", encoding="utf-8") as f:
        f.write(report.table(document))
    print(f"Written to {options.out}")


if __name__ == "__main__":
    try:
        main()
    except Invalid as e:
        sys.exit(f"live.py: {e}")
