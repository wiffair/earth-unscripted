import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from types import SimpleNamespace
import area_pipeline

class GeneratorDependencyIdentity(unittest.TestCase):
    def test_extrema_dependency_invalidates_prepared_cache(self):
        self.assert_dependency_invalidates("convex_extrema.py")

    def test_optional_area_policy_invalidates_prepared_cache(self):
        self.assert_dependency_invalidates("optional_areas.py")

    def test_parking_entrance_acquisition_invalidates_prepared_cache(self):
        self.assert_dependency_invalidates("parking_sources.py")

    def test_finite_surface_portal_policy_invalidates_prepared_cache(self):
        self.assert_dependency_invalidates("surface_portals.py")

    def test_published_clearance_code_and_facts_invalidate_prepared_cache(self):
        for dependency in ("WorldData/clearances.py","WorldData/clearance-evidence.json"):
            with self.subTest(dependency=dependency):self.assert_dependency_invalidates(dependency)

    def assert_dependency_invalidates(self,name):
        # Copy only bytes requested by production identity calculation, then
        # change the hull dependency alone. No prepared outputs are modified.
        original = area_pipeline.ROOT
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            class CaptureRoot:
                def __truediv__(self, name):
                    target = root / name
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes((original / name).read_bytes())
                    return target
            frame = SimpleNamespace(identity=lambda: {"fixture": "stable"})
            with patch.object(area_pipeline, "ROOT", CaptureRoot()):
                before = area_pipeline.generator_identity(frame)
            dependency = root / name
            self.assertTrue(dependency.exists(), "Source input must be a generator dependency")
            dependency.write_bytes(dependency.read_bytes() + b"\n# distinct hull implementation\n")
            with patch.object(area_pipeline, "ROOT", root):
                self.assertNotEqual(before, area_pipeline.generator_identity(frame))
