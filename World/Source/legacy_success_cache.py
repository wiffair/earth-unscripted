"""Reuse only the exact reviewed successful parent recipe, preserving its label.

The junction fix removes competing surface owners; successful parent profiles
already satisfy the stronger old constraints. Any unrelated numeric change
disables this compatibility path rather than adopting unreviewed generations.
"""
from pathlib import Path
import hashlib
import json


def parent_versions(root, frame, os_buildings):
    root = Path(root)
    policy_path = root / 'Compatibility/JunctionOwnerParent/policy.json'
    try:
        policy = json.loads(policy_path.read_text())
        if policy['schema'] != 1:
            return []
        for name in policy['overrides']:
            if hashlib.sha256((root/name).read_bytes()).hexdigest() != policy['reviewedCurrentSha256'][name]:
                return []
        digest = hashlib.sha256()
        for name in policy['files']:
            path = root / policy['overrides'].get(name, name)
            data = path.read_bytes()
            if hashlib.sha256(data).hexdigest() != policy['sha256'][name]:
                return []
            digest.update(data)
        for name in policy['optional']:
            data = (root / name).read_bytes()
            if hashlib.sha256(data).hexdigest() != policy['sha256'][name]:
                return []
            digest.update(data)
        digest.update(json.dumps(frame.identity(), sort_keys=True).encode())
        versions = []
        for mode in ([True] if os_buildings else [True, False]):
            candidate = digest.copy()
            candidate.update(b'|os-buildings:on' if mode else b'|os-buildings:off')
            versions.append(candidate.hexdigest())
        return versions
    except (OSError, KeyError, TypeError, ValueError):
        return []
