"""Reads a what-if preview (az deployment group what-if --no-pretty-print -o json) and passes it only when it changes
what db-move.yml expects. Prints one line per resource, then the counts, and exits 1 on anything else.

usage: python3 what_if_gate.py <preview.json> --create <database>   the move's new database: exactly that one database
                                                                    created, on the free tier with AutoPause, and
                                                                    nothing deleted
       python3 what_if_gate.py <preview.json> --switch              a switch: nothing created and nothing deleted

The lines name each resource by its type and name only, never its id, which holds the subscription.
"""

import json
import sys

FREE_TIER = ("GP_S_Gen5", True, "AutoPause")


def type_and_name(resource_id: str) -> tuple[str, str]:
    """The resource's type and name, from the part of its id after the resource group."""
    parts = resource_id.split("/providers/", 1)[-1].split("/")
    return "/".join([parts[0]] + parts[1::2]), "/".join(parts[2::2])


def gate(preview: dict, create: str | None) -> tuple[list[str], bool]:
    """
    The lines to print, and whether the preview passes. create is the database to create, or None for a switch. A
    preview that did not succeed, or holds no list of changes, refuses in both modes: a failed or partial what-if would
    otherwise count no create and no delete.
    """
    status = preview.get("status") if isinstance(preview, dict) else None
    changes = preview.get("changes") if isinstance(preview, dict) else None
    if status != "Succeeded" or not isinstance(changes, list):
        return [f"::error::The preview did not succeed (status {status}) or lists no changes: nothing is deployed."], False
    lines, counts = [], {}
    created, deleted, sku = [], [], None
    for change in changes:
        kind = change.get("changeType", "Unknown")
        counts[kind] = counts.get(kind, 0) + 1
        resource = change.get("resourceId", "")
        resource_type, name = type_and_name(resource)
        lines.append(f"what-if: {kind} {resource_type} {name}")
        if kind == "Create":
            created.append(resource)
            if create is not None and resource.lower().endswith("/databases/" + create.lower()):
                after = change.get("after") or {}
                properties = after.get("properties") or {}
                sku = ((after.get("sku") or {}).get("name"), properties.get("useFreeLimit"),
                       properties.get("freeLimitExhaustionBehavior"))
        elif kind == "Delete":
            deleted.append(resource)
    lines.append("what-if counts: " + ", ".join(f"{n} {k}" for k, n in sorted(counts.items())))
    lines.append(f"what-if counts: {len(created)} to create, {len(deleted)} to delete")
    if create is None:
        if created or deleted:
            lines.append(f"::error::A switch's preview must create and delete nothing: it creates {len(created)} "
                         f"resource(s) and deletes {len(deleted)}. Run it right after main's last deploy.")
            return lines, False
        return lines, True
    if len(created) != 1 or sku is None or deleted:
        lines.append(f"::error::The preview must create one database, {create}, and delete none: it creates "
                     f"{len(created)} resource(s) and deletes {len(deleted)}.")
        return lines, False
    name, free, behavior = sku
    lines.append(f"what-if: the new database {create}: sku {name}, useFreeLimit {str(free).lower()}, "
                 f"freeLimitExhaustionBehavior {behavior}")
    if sku != FREE_TIER:
        lines.append("::error::The new database is not on the free tier with AutoPause: GP_S_Gen5, useFreeLimit true, "
                     "freeLimitExhaustionBehavior AutoPause.")
        return lines, False
    return lines, True


def main(argv: list[str]) -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")
    if len(argv) == 2 and argv[1] == "--switch":
        create = None
    elif len(argv) == 3 and argv[1] == "--create":
        create = argv[2]
    else:
        print(__doc__, file=sys.stderr)
        return 2
    with open(argv[0], encoding="utf-8") as preview:
        lines, passed = gate(json.load(preview), create)
    print("\n".join(lines))
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
