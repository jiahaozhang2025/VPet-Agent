"""Build the Windows plugin and assemble the installable release archive."""
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parent


def main():
    subprocess.run([
        "dotnet", "build", "src/VPetCompanion.csproj", "-c", "Release",
        "-p:DebugType=None", "-p:DebugSymbols=false",
    ], cwd=ROOT, check=True)
    output = ROOT / "dist"
    output.mkdir(exist_ok=True)
    mod = "VPet-Agent"
    files = {
        f"{mod}/info.lps": ROOT / "mod" / mod / "info.lps",
        # VPet shows icon.png in mod settings and requires it (500 KB max) for Workshop uploads.
        f"{mod}/icon.png": ROOT / "mod" / mod / "icon.png",
        f"{mod}/plugin/VPetCompanion.dll": ROOT / "src/bin/Release/net8.0-windows/VPetCompanion.dll",
        **{name: ROOT / name for name in ("configure.py", "hook.py", "claude_pet.py", "README.md")},
    }
    for doc in (ROOT / "docs").rglob("*"):
        if doc.is_file():
            files[doc.relative_to(ROOT).as_posix()] = doc
    target = output / "VPet-Agent-windows.zip"
    with TemporaryDirectory(dir=output) as tmp:
        archive = Path(tmp) / target.name
        with ZipFile(archive, "w", ZIP_DEFLATED) as bundle:
            for name, source in files.items():
                bundle.write(source, name)
        archive.replace(target)
    print(target)


if __name__ == "__main__":
    main()
