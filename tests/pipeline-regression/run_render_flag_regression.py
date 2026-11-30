"""Granted-slot runner: exact RenderOrderInfo extraction, isolated net48 build/run.

Preparing this file does not execute extraction or any production code. Run only
after the CEO grants the shared build/test slot for this specific fixture.
"""

import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys


HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
DEFAULT_MSBUILD = Path(r"C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe")


def sha256(data):
    return hashlib.sha256(data).hexdigest().upper()


def dump(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def extract_method(source_bytes, signature="public void RenderOrderInfo()"):
    """Trích nguyên văn một phương thức trong whitelist, không đổi body production."""
    source = source_bytes.decode("utf-8-sig")
    matches = list(re.finditer(r"^[ \t]*" + re.escape(signature) + r"[ \t]*\r?$", source, re.MULTILINE))
    if len(matches) != 1:
        raise ValueError("Expected exactly one declaration: " + signature)
    start = matches[0].start()
    cursor = matches[0].end()
    while cursor < len(source) and source[cursor].isspace():
        cursor += 1
    if cursor == len(source) or source[cursor] != "{":
        raise ValueError("RenderOrderInfo body opening brace missing.")
    depth = 0
    state = "code"
    opening = cursor
    while cursor < len(source):
        char = source[cursor]
        pair = source[cursor:cursor + 2]
        if state == "line-comment":
            if char == "\n":
                state = "code"
        elif state == "block-comment":
            if pair == "*/":
                state = "code"
                cursor += 1
        elif state in ("string", "char"):
            if char == "\\":
                cursor += 1
            elif char == ('"' if state == "string" else "'"):
                state = "code"
        elif state == "verbatim-string":
            if pair == '""':
                cursor += 1
            elif char == '"':
                state = "code"
        else:
            if pair == "//":
                state = "line-comment"
                cursor += 1
            elif pair == "/*":
                state = "block-comment"
                cursor += 1
            elif source.startswith('$@"', cursor) or source.startswith('@$"', cursor):
                state = "verbatim-string"
                cursor += 2
            elif pair == '@"':
                state = "verbatim-string"
                cursor += 1
            elif char == '"':
                state = "string"
            elif char == "'":
                state = "char"
            elif char == "{":
                depth += 1
            elif char == "}":
                depth -= 1
                if depth == 0:
                    end = cursor + 1
                    method = source[start:end]
                    return method, {
                        "start_line": source.count("\n", 0, start) + 1,
                        "end_line": source.count("\n", 0, end) + 1,
                        "body_offset": opening - start,
                    }
                if depth < 0:
                    raise ValueError("Unexpected closing brace in method.")
        cursor += 1
    raise ValueError("Unterminated method, string or comment; refusing extraction.")


def extract_members(raw, legacy_baseline):
    source = raw.decode("utf-8-sig")
    signatures = ["public void RenderOrderInfo()"]
    validation = "private bool ValidateDatabaseFile(DataTable PO, string selectedOrder)"
    if legacy_baseline:
        if validation in source or "_renderLock" in source:
            raise ValueError("Legacy baseline must predate selected-PO render locking/validation contract.")
    else:
        signatures.append(validation)
        core_matches = re.findall(r"^[ \t]*(private void RenderOrderInfoCore\((?:string selectedOrder)?\))[ \t]*\r?$", source, re.M)
        if len(core_matches) > 1:
            raise ValueError("Ambiguous RenderOrderInfoCore helper.")
        if core_matches:
            signatures.append(core_matches[0])
        elif re.search(r"\bRenderOrderInfoCore\s*\(", source):
            raise ValueError("RenderOrderInfoCore exists outside the explicit signature whitelist.")
    members, metadata = [], {}
    for signature in signatures:
        body, span = extract_method(raw, signature)
        members.append(body)
        metadata[signature] = {"sha256": sha256(body.encode("utf-8")), "span": span}
    field_names = ["IsRender"] if legacy_baseline else ["IsRender", "_renderLock", "_validatedOrderNo"]
    for name in field_names:
        pattern = r"^[ \t]*private[ \t]+(?:(?:volatile|readonly)[ \t]+)?(?:bool|string|object)[ \t]+" + re.escape(name) + r"\b[^;\r\n]*;"
        fields = list(re.finditer(pattern, source, re.M))
        if len(fields) != 1:
            raise ValueError("Missing or ambiguous production field: " + name)
        field = fields[0].group(0)
        members.append(field)
        metadata[name] = {"sha256": sha256(field.encode("utf-8")), "span": {"start_line": source.count("\n", 0, fields[0].start()) + 1}}
    return "\n".join(members), metadata


def verify_sha(path, expected):
    data = path.read_bytes()
    actual = sha256(data)
    if not re.fullmatch(r"[0-9A-Fa-f]{64}", expected) or actual != expected.upper():
        raise ValueError("Source SHA mismatch for " + str(path) + ": actual " + actual)
    return data


def run_variant(label, source_path, expected_sha, artifact_root, msbuild):
    raw = verify_sha(source_path, expected_sha)
    members, member_metadata = extract_members(raw, label == "baseline")
    main_metadata = member_metadata["public void RenderOrderInfo()"]
    destination = artifact_root / label
    destination.mkdir()
    generated = destination / "RenderOrderInfo.g.cs"
    wrapper = ("using System;\nusing System.Data;\nnamespace PipelineRenderRegression\n{\n"
               "    internal sealed partial class PPOInfo\n    {\n" + members + "\n    }\n}\n")
    generated.write_bytes(wrapper.encode("utf-8"))
    project = HERE / "RenderFlagRegression.csproj"
    metadata = {
        "kind": "expected-defect-control" if label == "baseline" else "current-product-regression",
        "source": str(source_path), "source_sha256": sha256(raw),
        "extracted_method_sha256": main_metadata["sha256"],
        "extracted_members": member_metadata,
        "generated_source_sha256": sha256(generated.read_bytes()), "method_span": main_metadata["span"],
        "fixtures": {name: sha256((HERE / name).read_bytes())
                     for name in ("Harness.cs", "RenderFlagRegression.csproj", "run_render_flag_regression.py")},
        "boundaries": ["MES, PO history, UI/Invoke, logger, DB-file result, code count, UI update and counter scheduling are fakes",
                       "current RenderOrderInfo, optional whitelisted RenderOrderInfoCore, bool ValidateDatabaseFile and render fields extracted unchanged",
                       "legacy baseline uses legacy void-validation adapter; no application assembly/live Globals/DB/network/device is loaded"],
    }
    command = [str(msbuild), str(project), "/t:Build", "/nologo", "/v:minimal",
               "/p:Configuration=Release", "/p:Platform=x64", "/p:BuildProjectReferences=false",
               "/p:FixtureArtifacts=" + str(destination), "/p:GeneratedSource=" + str(generated)]
    metadata["build_command"] = command
    dump(destination / "metadata.json", metadata)
    with (destination / "build.log").open("w", encoding="utf-8") as log:
        result = subprocess.run(command, cwd=destination, stdout=log, stderr=subprocess.STDOUT, check=False, timeout=90)
    metadata["build_exit_code"] = result.returncode
    dump(destination / "metadata.json", metadata)
    if result.returncode != 0:
        raise RuntimeError(label + " build failed, exit " + str(result.returncode) + "; inspect " + str(destination / "build.log"))
    executable = destination / "bin" / "RenderFlagRegression.exe"
    metadata["executable_sha256"] = sha256(executable.read_bytes())
    run_command = [str(executable), str(destination / "results.json"), label]
    metadata["run_command"] = run_command
    dump(destination / "metadata.json", metadata)
    with (destination / "run.log").open("w", encoding="utf-8") as log:
        result = subprocess.run(run_command, cwd=destination, stdout=log, stderr=subprocess.STDOUT, check=False, timeout=90)
    metadata["run_exit_code"] = result.returncode
    metadata["source_sha256_after"] = sha256(source_path.read_bytes())
    metadata["fixture_sha256_after"] = {name: sha256((HERE / name).read_bytes()) for name in metadata["fixtures"]}
    dump(destination / "metadata.json", metadata)
    if metadata["source_sha256_after"] != metadata["source_sha256"]:
        raise RuntimeError("Source changed during regression: " + str(source_path))
    if metadata["fixture_sha256_after"] != metadata["fixtures"]:
        raise RuntimeError("Fixture changed during regression.")
    if result.returncode != 0:
        raise RuntimeError(label + " regression failed, exit " + str(result.returncode) + "; inspect " + str(destination / "run.log"))
    summary = json.loads((destination / "results.json").read_text(encoding="utf-8-sig"))
    expected_cases = 10 if label == "baseline" else 18
    if summary["case_count"] != expected_cases or summary["failed_count"] != 0:
        raise RuntimeError("Incomplete or failing regression output for " + label)
    if label == "baseline":
        if summary["product_pass_count"] != 0 or summary["expected_defect_count"] != 8 or not summary["control_assertions_satisfied"]:
            raise RuntimeError("Baseline did not reproduce all eight expected stale-flag defects.")
    elif summary["product_pass_count"] != expected_cases or summary["expected_defect_count"] != 0:
        raise RuntimeError("Current product regression did not pass all eighteen cases.")
    return {"kind": metadata["kind"], "artifact_directory": str(destination),
            "source_sha256": metadata["source_sha256"],
            "extracted_method_sha256": metadata["extracted_method_sha256"],
            "build_exit_code": metadata["build_exit_code"], "run_exit_code": metadata["run_exit_code"],
            "product_pass_count": summary["product_pass_count"],
            "expected_defect_count": summary["expected_defect_count"], "failed_count": summary["failed_count"]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=REPO / "MASAN-SERIALIZATION/Views/ProductionInfo/PPOInfo.cs")
    parser.add_argument("--expected-source-sha", required=True)
    parser.add_argument("--coordination", type=Path, required=True)
    parser.add_argument("--slot-owner", required=True)
    parser.add_argument("--grant", required=True)
    parser.add_argument("--artifacts", type=Path, required=True, help="New directory outside the checkout.")
    parser.add_argument("--msbuild", type=Path, default=DEFAULT_MSBUILD)
    parser.add_argument("--baseline-source", type=Path)
    parser.add_argument("--expected-baseline-sha")
    args = parser.parse_args()
    slot = (args.coordination.resolve() / "BUILD-SLOT.md").read_text(encoding="utf-8-sig")
    owner = re.search(r"^Owner:[ \t]*([^\r\n]+)", slot, re.M)
    if not args.grant.strip() or not args.slot_owner.strip() or not owner or owner.group(1).strip() != args.slot_owner.strip() or not re.search(r"^State:[ \t]*HELD[ \t]*\r?$", slot, re.M):
        parser.error("Actual CEO grant and BUILD-SLOT HELD by the exact supplied owner are required.")
    artifact_root = args.artifacts.resolve()
    if artifact_root == REPO or REPO in artifact_root.parents:
        parser.error("All generated sources, build output and results must stay outside the checkout.")
    if bool(args.baseline_source) != bool(args.expected_baseline_sha):
        parser.error("Baseline source and exact expected baseline SHA must be supplied together.")
    if not args.msbuild.is_file():
        parser.error("MSBuild executable not found: " + str(args.msbuild))
    verify_sha(args.source.resolve(), args.expected_source_sha)
    if args.baseline_source:
        verify_sha(args.baseline_source.resolve(), args.expected_baseline_sha)
    artifact_root.mkdir(parents=True, exist_ok=False)
    summary = {"current": None, "baseline_control": None, "failure": None, "grant": args.grant, "slot": slot}
    try:
        summary["current"] = run_variant("current", args.source.resolve(), args.expected_source_sha, artifact_root, args.msbuild)
        if args.baseline_source:
            summary["baseline_control"] = run_variant("baseline", args.baseline_source.resolve(), args.expected_baseline_sha, artifact_root, args.msbuild)
    except Exception as error:
        summary["failure"] = str(error)
        dump(artifact_root / "summary.json", summary)
        print(json.dumps(summary, ensure_ascii=False))
        return 1
    dump(artifact_root / "summary.json", summary)
    print(json.dumps(summary, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
