"""The projects of the benchmark. The same arguments always give the same text."""

KINDS = ("scalar", "crossfile", "shared", "cases", "branches")


def method(kind, i, change=0, broken=False, contract=0):
    """One method with its rule. 'change' alters the instructions and not the meaning, 'contract' the rule and not the code."""
    requires = f"total >= 0L && paid >= {-contract}L" if contract else "total >= 0L && paid >= 0L"
    head = f"  [Verify]\n  public static long {kind.capitalize()}{i}(long total, long paid)\n  {{\n    Spec.Requires({requires});\n    Spec.Ensures((long result) => result >= 0L);\n"
    # Every method has a number of its own, so that no two have the same proof file.
    condition = "true" if broken else "total > paid"
    own = f"{i + 1}L + {change}L"
    body = {
        "scalar": f"    return {condition} ? unchecked(total - paid) : {own};\n",
        "crossfile": f"    return {condition} ? unchecked(total - paid) : Other.Number{i}() + {change}L;\n",
        "shared": f"    return {condition} ? unchecked(total - paid) : Other.Shared({i}L) + {change}L;\n",
        "cases": f"    return {condition} ? unchecked(total - paid) : (paid % 4L) switch {{ 0L => {own}, 1L => 2L, 2L => 3L, _ => 4L }};\n",
        "branches": "".join(f"    if (total == {100 * (n + 1) + i}L) return {n}L;\n" for n in range(12)) + f"    return {condition} ? unchecked(total - paid) : {own};\n",
    }[kind]
    return head + body + "  }\n"


def project(methods, kinds=("scalar",), changed=None, broken=None, contract=None, shifted=False, changes=1):
    """The files of a project. 'changed', 'broken' and 'contract' name one method by its number; 'shifted' adds a method before all others, which moves every token."""
    text = "using Selvage;\npublic static class M\n{\n" + ("  public static int Added() => 1;\n" if shifted else "")
    for i in range(methods):
        text += method(kinds[i % len(kinds)], i, changes if i == changed else 0, i == broken, 1 if i == contract else 0)
    other = "public static class Other\n{\n  public static long Shared(long n) => n >= 0L ? 1L : 2L;\n"
    other += "".join(f"  public static long Number{i}() => {i + 1}L;\n" for i in range(methods) if kinds[i % len(kinds)] == "crossfile") + "}\n"
    return {"M.cs": text + "}\n", "Other.cs": other}
