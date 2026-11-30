"""Trích nguyên phương thức PO; chỉ chạy khi CEO đã cấp build/test slot."""
import argparse
import hashlib
import json
import pathlib
import re
import subprocess


def sha(value):
    return hashlib.sha256(value.encode("utf-8")).hexdigest()


def masked(source):
    token = re.compile(r'//[^\n]*|/\*.*?\*/|@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'', re.S)
    return token.sub(lambda match: re.sub(r'[^\n]', ' ', match.group()), source)


def member(source, pattern, name):
    clean = masked(source)
    matches = list(re.finditer(pattern, clean, re.M))
    if len(matches) != 1:
        raise ValueError(f"Source drift: {name}: expected exactly one declaration, found {len(matches)}")
    start = matches[0].start()
    opening = clean.find("{", matches[0].end())
    depth = 0
    for index in range(opening, len(clean)):
        if clean[index] == "{":
            depth += 1
        elif clean[index] == "}":
            depth -= 1
            if depth == 0:
                return source[start:index + 1]
    raise ValueError("Unbalanced declaration: " + name)


PO_METHODS = [
    "btnPO_Click", "TryEnterEditing", "HandlePOClickInReadyState", "HandlePOClickInEditingState",
    "ConfigureSavingMode", "ValidateOrderForSaving", "SaveProductionData", "SaveToDatabase",
    "HandleRunButtonInReadyState", "PrepareProductionData", "HandleRunButtonInRunningState",
    "HandleCheckingQueueState", "HandleSaveProductionDate", "RestoreProductionDateMode",
    "SetEditMode", "ConfigurePreparingMode", "RestoreAfterRunning",
    "RenderOrderInfo", "ValidateDatabaseFile", "UpdateOrderInfoUI", "ExecuteSavingProcess",
    "LoadProductionRecords", "ResetAndCalculateCounters", "UpdateAWSCounters", "ResetCounters",
    "CalculateCounters", "ProcessDataRows", "UpdateCountersByStatus", "CalculateCartonID",
    "HandleSaveSuccess", "HandleSaveError", "HandleSaveException", "UpdateStatusMessage",
    "HandleProductionDateInReadyState", "ConfigureProductionDateEditMode",
]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--repo", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--ref", default="working-tree")
    args = parser.parse_args()
    repo, output = pathlib.Path(args.repo).resolve(), pathlib.Path(args.output).resolve()
    if output == repo or repo in output.parents:
        raise ValueError("Generated source must stay outside repository")
    if output.exists():
        raise ValueError("Use a fresh extraction output; existing artifacts are never overwritten")
    inputs, members = {}, {}

    def read(path):
        if args.ref == "working-tree":
            value = (repo / path).read_text(encoding="utf-8-sig")
        else:
            value = subprocess.check_output(["git", "show", args.ref + ":" + path], cwd=repo).decode("utf-8-sig")
        inputs[path] = sha(value)
        return value

    po = read("MASAN-SERIALIZATION/Views/ProductionInfo/PPOInfo.cs")
    main_source = read("MASAN-SERIALIZATION/FMain.cs")
    production = read("MASAN-SERIALIZATION/Production/ProductionHelper.cs")
    globals_source = read("MASAN-SERIALIZATION/Infrastructure/Globals.cs")

    def extract(source, name, kind="method"):
        pattern = (r'^\s*(?:public|private|internal|protected)\s+(?:static\s+)?[\w<>,?\[\]]+\s+' + re.escape(name) + r'\s*\([^;{}]*\)') if kind == "method" else (r'^\s*public\s+(?:class|enum)\s+' + re.escape(name) + r'\b')
        result = member(source, pattern, name)
        members[name] = {"sha256": sha(result), "source": result}
        return result

    po_members = [extract(po, name) for name in PO_METHODS]
    main_members = [extract(main_source, name) for name in ["btnAppClose_Click", "TryBeginApplicationClose", "TryPrepareApplicationClose"]]
    enums = [extract(production, name, "type") for name in ["e_Production_State", "e_Production_Status", "e_AWS_Send_Status", "e_AWS_Recive_Status", "TResult"]]
    counters = [extract(production, name, "type") for name in ["Product_Counter", "AWS_Send_Counter", "AWS_Recived_Counter"]]
    pending = re.findall(r'^\s*public\s+static\s+bool\s+HasPendingWork\s*=>[^;]+;', masked(globals_source), re.M)
    if len(pending) != 1:
        raise ValueError("Source drift: expected one HasPendingWork property")
    pending_match = re.search(r'^\s*public\s+static\s+bool\s+HasPendingWork\s*=>[^;]+;', masked(globals_source), re.M)
    pending_source = globals_source[pending_match.start():pending_match.end()]
    members["HasPendingWork"] = {"sha256": sha(pending_source), "source": pending_source}
    header = "using System;\nusing System.Data;\nusing System.Drawing;\nusing System.Collections.Generic;\nusing System.Linq;\nusing Production = WorkflowRegression;\nusing Task = WorkflowRegression.FakeTask;\nusing Thread = WorkflowRegression.FakeThread;\n"
    generated = header + "namespace WorkflowRegression {\npartial class PPOInfo {\n" + "\n".join(po_members) + "\n}\npartial class FMain {\n" + "\n".join(main_members) + "\n}\n" + "\n".join(enums) + "\npartial class ProductionOrder {\n" + "\n".join(counters) + "\n}\nstatic partial class Globals_Database {\n" + pending_source + "\n}\n}\n"
    output.mkdir(parents=True)
    (output / "Production.Workflow.cs").write_text(generated, encoding="utf-8")
    (output / "extraction.json").write_text(json.dumps({
        "reference": args.ref, "inputSha256": inputs, "generatedSha256": sha(generated), "members": members,
        "coverage": "Nguyên phương thức PO/FMain được biên dịch lại trong namespace fixture; không thay quyết định. Fake UI/DAO/scheduler/process exit; không tham chiếu app assembly hay gọi app constructor."
    }, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({"generated": str(output / "Production.Workflow.cs"), "memberCount": len(members), "sha256": sha(generated)}))


if __name__ == "__main__":
    main()
