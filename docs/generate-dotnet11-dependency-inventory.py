"""Generate a sanitized package snapshot from previously restored projects."""
import json
import subprocess
from pathlib import Path

PROJECTS = [
    "src/dotnet/Apps/MemeApp.Apps.Mobile/MemeApp.Apps.Mobile.csproj",
    "src/dotnet/Apps/MemeApp.Local.AppHost/MemeApp.Local.AppHost.csproj",
    "src/dotnet/Apps/MemeApp.Apps.SystemHost/MemeApp.Apps.SystemHost.csproj",
    "src/dotnet/Apps/MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj",
    "src/dotnet/Apps/MemeApp.Local.Server/MemeApp.Local.Server.csproj",
    "tests/MemeApp.Local.Rpc.Smoke/MemeApp.Local.Rpc.Smoke.csproj",
    "test-impl/users-model/UsersModel.Checks.csproj",
]

results = []
for project in PROJECTS:
    output = subprocess.check_output(
        ["dotnet", "list", project, "package", "--include-transitive",
         "--no-restore", "--format", "json"],
        text=True, encoding="utf-8-sig",
    )
    for item in json.loads(output)["projects"]:
        for framework in item["frameworks"]:
            def packages(key):
                return [{"id": p["id"], "resolved": p["resolvedVersion"]}
                        for p in framework.get(key, [])]

            results.append({
                "project": project,
                "framework": framework["framework"],
                "direct": packages("topLevelPackages"),
                "transitive": packages("transitivePackages"),
            })

Path("docs/dotnet11-resolved-dependencies.json").write_text(
    json.dumps(results, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
)
