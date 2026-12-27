#!/usr/bin/env python3
"""Validate packed QsNet NuGet packages and integration core dependencies."""

from __future__ import annotations

import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

EXPECTED_PACKAGES: dict[str, set[str]] = {
    "QsNet": {"net10.0", ".NETStandard2.0"},
    "QsNet.AspNetCore": {"net10.0"},
    "QsNet.Flurl": {"net10.0", ".NETStandard2.0"},
    "QsNet.Refit": {"net10.0", ".NETStandard2.0"},
    "QsNet.RestSharp": {"net10.0", ".NETStandard2.0"},
}


def _local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def _child(elem: ET.Element, name: str) -> ET.Element | None:
    for child in elem:
        if _local(child.tag) == name:
            return child
    return None


def _children(elem: ET.Element, name: str) -> list[ET.Element]:
    return [child for child in elem if _local(child.tag) == name]


def validate_package(pkg_dir: Path, pkg_id: str, expected_tfms: set[str], expected_version: str) -> list[str]:
    errors: list[str] = []
    nupkg = pkg_dir / f"{pkg_id}.{expected_version}.nupkg"
    if not nupkg.is_file():
        return [f"Missing package: {nupkg}"]

    with zipfile.ZipFile(nupkg, "r") as zf:
        nuspecs = [n for n in zf.namelist() if n.endswith(".nuspec") and "/" not in n]
        if len(nuspecs) != 1:
            return [f"{nupkg.name}: expected 1 root .nuspec, found {nuspecs}"]
        root = ET.fromstring(zf.read(nuspecs[0]))

    metadata = _child(root, "metadata")
    if metadata is None:
        return [f"{nupkg.name}: missing <metadata> element"]

    actual_id = (_child(metadata, "id").text or "").strip() if _child(metadata, "id") is not None else ""
    actual_ver = (_child(metadata, "version").text or "").strip() if _child(metadata, "version") is not None else ""
    if actual_id != pkg_id:
        errors.append(f"{nupkg.name}: expected <id>{pkg_id}</id>, got '{actual_id}'")
    if actual_ver != expected_version:
        errors.append(f"{nupkg.name}: expected <version>{expected_version}</version>, got '{actual_ver}'")

    deps = _child(metadata, "dependencies")
    if deps is None:
        errors.append(f"{nupkg.name}: missing <dependencies> element")
        return errors

    groups = _children(deps, "group")
    actual_tfms: set[str] = set()
    for group in groups:
        tfm = group.attrib.get("targetFramework", "").strip()
        if not tfm:
            errors.append(f"{nupkg.name}: <dependencies>/<group> missing targetFramework")
            continue
        actual_tfms.add(tfm)
        if pkg_id != "QsNet":
            qsnet_deps = [
                d for d in _children(group, "dependency") if d.attrib.get("id") == "QsNet"
            ]
            if not qsnet_deps:
                errors.append(
                    f"{nupkg.name} [{tfm}]: missing required core dependency <dependency id=\"QsNet\" version=\"{expected_version}\" />"
                )
            else:
                for dep in qsnet_deps:
                    dep_ver = dep.attrib.get("version", "")
                    if dep_ver != expected_version:
                        errors.append(
                            f"{nupkg.name} [{tfm}]: expected QsNet dependency version '{expected_version}', got '{dep_ver}'"
                        )

    missing_tfms = expected_tfms - actual_tfms
    if missing_tfms:
        errors.append(
            f"{nupkg.name}: missing expected dependency target framework(s): {sorted(missing_tfms)} (found {sorted(actual_tfms)})"
        )

    return errors


def main(argv: list[str]) -> int:
    if len(argv) != 3:
        print(f"Usage: {argv[0]} <artifacts_dir> <expected_version>", file=sys.stderr)
        return 2

    pkg_dir = Path(argv[1]).resolve()
    expected_version = argv[2].strip()
    if not expected_version:
        print("Expected version must not be empty", file=sys.stderr)
        return 2
    if not pkg_dir.is_dir():
        print(f"Artifacts directory does not exist: {pkg_dir}", file=sys.stderr)
        return 2

    all_errors: list[str] = []
    for pkg_id, expected_tfms in EXPECTED_PACKAGES.items():
        errs = validate_package(pkg_dir, pkg_id, expected_tfms, expected_version)
        if errs:
            all_errors.extend(errs)
        else:
            tfms = ", ".join(sorted(expected_tfms))
            role = "core package" if pkg_id == "QsNet" else f"declares QsNet {expected_version}"
            print(f"OK {pkg_id}.{expected_version}.nupkg ({tfms}; {role})")

    if all_errors:
        print("NuGet package validation failed:", file=sys.stderr)
        for err in all_errors:
            print(f"  - {err}", file=sys.stderr)
        return 1

    print(f"All {len(EXPECTED_PACKAGES)} QsNet NuGet packages verified cleanly for version {expected_version}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
