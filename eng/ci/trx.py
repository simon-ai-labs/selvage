"""Reads the results of dotnet test: shared by check_tests.py, times.py and weights.py."""
import collections
import pathlib
import xml.etree.ElementTree as ET

Result = collections.namedtuple("Result", "file assembly type method seconds outcome")


def results(directory):
    """Every result below the directory. A test with several rows has one result per row; the names are None if the report does not say what ran."""
    for path in sorted(pathlib.Path(directory).rglob("*.trx")):
        root = ET.parse(path).getroot()  # nosemgrep: python.lang.security.use-defused-xml-parse.use-defused-xml-parse - reports written by the same run
        tests = {}
        for test in root.iterfind(".//{*}UnitTest"):
            method = test.find("{*}TestMethod")
            tests[test.get("id")] = (test.get("storage", "").replace("\\", "/").rsplit("/", 1)[-1].lower().removesuffix(".dll"),
                                     None if method is None else method.get("className"), None if method is None else method.get("name"))
        for result in root.iterfind(".//{*}UnitTestResult"):
            hours, minutes, seconds = (result.get("duration") or "0:0:0").split(":")
            yield Result(path, *tests.get(result.get("testId"), ("?", None, None)), int(hours) * 3600 + int(minutes) * 60 + float(seconds), result.get("outcome", "none"))
