"""Build with the existing SDK Dockerfile on CI; export only runtime artifacts."""

import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile


def docker(*arguments, capture=False, timeout=1200):
    """Docker-i shell olmadan ve mehdud vaxtla isledir; credentials oxumur."""
    result = subprocess.run(["docker", *arguments], check=True, timeout=timeout,
                            text=True, stdout=subprocess.PIPE if capture else None)
    return result.stdout.strip() if capture else None


def export_application(image, destination):
    """Yalniz bu cagirisin yaratdigi dayandirilmis konteynerden app fayllarini goturur."""
    container = docker("create", image, capture=True, timeout=60)
    if not re.fullmatch(r"[0-9a-f]{64}", container or ""):
        raise ValueError("Unexpected export container identity")
    try:
        destination.mkdir()
        docker("cp", container + ":/app/.", str(destination), timeout=180)
    finally:
        docker("rm", container, timeout=60)


def validate_application(directory, assembly):
    """Yarimciq export-u ugurlu deploy paketi kimi qebul etmir."""
    for extension in (".dll", ".deps.json", ".runtimeconfig.json"):
        path = directory / (assembly + extension)
        if not path.is_file() or path.stat().st_size == 0:
            raise ValueError("Incomplete runtime artifacts: " + assembly)


def prepare(root, revision):
    """Evvel her iki image-i qurur; yalniz tam export-dan sonra CI paketinin Dockerfile-ini deyisir."""
    if not re.fullmatch(r"[0-9a-f]{40}", revision):
        raise ValueError("Expected a full Git commit SHA")
    staging = root / ".deploy-publish"
    if staging.exists():
        raise ValueError("Runtime staging must be fresh")
    runtime_dockerfile = root / "deploy/api/Dockerfile.prebuilt"
    if not runtime_dockerfile.is_file():
        raise ValueError("Missing runtime Dockerfile")
    with tempfile.TemporaryDirectory(prefix="ecafe-runner-publish-") as temporary:
        applications = Path(temporary)
        for service, assembly in (("api", "ECafe.Api"), ("migrator", "ECafe.Migrator")):
            image = "ecafe-runner-" + service + ":" + revision
            docker("build", "--platform", "linux/amd64", "--target", service, "--tag", image, str(root))
            export_application(image, applications / service)
            validate_application(applications / service, assembly)
            (applications / service / "ECafe.Release.json").write_text(
                json.dumps({"commit": revision, "builtOnRunner": True}) + "\n", encoding="utf-8")
        shutil.copytree(applications, staging)
        shutil.copyfile(runtime_dockerfile, root / "Dockerfile")
    print("Runtime deployment package prepared; no SDK compilation required on server.")


def main():
    """Sabit repo yolunda GitHub commit-i ucun izolyasiya edilmis deploy paketini hazirlayir."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--revision", required=True)
    args = parser.parse_args()
    prepare(Path(__file__).resolve().parents[2], args.revision)


if __name__ == "__main__":
    main()
