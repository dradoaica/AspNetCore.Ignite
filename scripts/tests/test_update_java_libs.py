"""Tests for scripts/update-java-libs.py: which jars count as shipped by the Apache.Ignite package, and which ones the
script adds because the package lacks them (the 2.19.0-rc0 package shipped ignite-calcite without most of its
dependencies, and no node could start).

    python3 -I -m unittest discover -s scripts/tests
"""

import contextlib
import importlib.util
import io
import unittest
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("update_java_libs", REPO / "scripts" / "update-java-libs.py")
updater = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(updater)

IGNITE = "org.apache.ignite"
# part of build/output/libs of the Apache.Ignite 2.19.0-rc0 package: ignite-calcite came without calcite-core, Jackson
# and slf4j, which its POM declares
RC0_JARS = ["cache-api-1.0.0.jar", "commons-codec-1.23.0.jar", "commons-lang3-3.21.0.jar",
            "ignite-calcite-2.19.0.jar", "ignite-core-2.19.0.jar", "ignite-indexing-2.19.0.jar",
            "ignite-spring-2.19.0.jar", "spring-core-6.2.19.jar"]


class PackageJarsTest(unittest.TestCase):
    def test_lists_the_jars_the_package_copies_to_libs(self):
        nupkg = io.BytesIO()
        with zipfile.ZipFile(nupkg, "w") as archive:
            for name in ("build/output/libs/ignite-core-2.19.0.jar", "build/output/libs/guava-33.7.2-jre.jar",
                         "build/output/config/default-config.xml", "lib/netstandard2.0/Apache.Ignite.Core.dll"):
                archive.writestr(name, b"")
        self.assertEqual(["ignite-core-2.19.0.jar", "guava-33.7.2-jre.jar"], updater.package_jars(nupkg.getvalue()))


class ShipsTest(unittest.TestCase):
    def test_matches_an_artifact_in_any_version(self):
        self.assertTrue(updater.ships(["guava-33.7.2-jre.jar"], "guava"))
        self.assertTrue(updater.ships(["joou-java-6-0.9.5.jar"], "joou-java-6"))
        self.assertTrue(updater.ships(RC0_JARS, "commons-codec"))

    def test_does_not_match_another_artifact_with_the_same_prefix(self):
        self.assertFalse(updater.ships(RC0_JARS, "commons-lang"))
        self.assertFalse(updater.ships(["jetty-util-ajax-12.1.15.jar"], "jetty-util"))


class PackagedModulesTest(unittest.TestCase):
    def test_are_the_ignite_jars_of_the_version(self):
        self.assertEqual(["ignite-calcite", "ignite-core", "ignite-indexing", "ignite-spring"],
                         updater.packaged_modules(RC0_JARS + ["ignite-json-2.18.0.jar"], "2.19.0"))


class SplitPackagedTest(unittest.TestCase):
    def test_a_dependency_the_package_lacks_is_unshipped_not_covered(self):
        declared = [(IGNITE, "ignite-core", "2.19.0"), ("org.apache.calcite", "calcite-core", "1.42.0"),
                    ("com.fasterxml.jackson.core", "jackson-core", "2.22.3"),
                    ("commons-codec", "commons-codec", "1.23.0")]
        covered, unshipped = updater.split_packaged(declared, RC0_JARS, set())
        self.assertEqual({(IGNITE, "ignite-core"), ("commons-codec", "commons-codec")}, covered)
        self.assertEqual([("org.apache.calcite", "calcite-core", "1.42.0"),
                          ("com.fasterxml.jackson.core", "jackson-core", "2.22.3")], unshipped)

    def test_a_shipped_jar_covers_its_artifact_in_another_version(self):
        covered, unshipped = updater.split_packaged([("commons-codec", "commons-codec", "1.20.0")], RC0_JARS, set())
        self.assertEqual({("commons-codec", "commons-codec")}, covered)
        self.assertEqual([], unshipped)

    def test_what_ignite_core_declares_is_covered_without_a_jar_and_other_missing_modules_are_not(self):
        core_declared = {(IGNITE, "ignite-commons"), ("org.jetbrains", "annotations")}
        declared = [(IGNITE, "ignite-commons", "2.19.0"), ("org.jetbrains", "annotations", "26.1.0"),
                    (IGNITE, "ignite-json", "2.19.0")]
        covered, unshipped = updater.split_packaged(declared, RC0_JARS, core_declared)
        self.assertEqual(core_declared, covered)
        self.assertEqual([(IGNITE, "ignite-json", "2.19.0")], unshipped)

    def test_a_dependency_declared_twice_is_listed_once(self):
        declared = [("org.slf4j", "slf4j-api", "2.0.19")] * 2
        self.assertEqual([("org.slf4j", "slf4j-api", "2.0.19")], updater.split_packaged(declared, RC0_JARS, set())[1])


class RequireTest(unittest.TestCase):
    def test_keeps_the_newest_of_two_required_versions(self):
        libs = {}
        with contextlib.redirect_stdout(io.StringIO()):
            updater.require(libs, "org.slf4j", "slf4j-api", "2.0.19")
            updater.require(libs, "org.slf4j", "slf4j-api", "1.7.36")
        self.assertEqual({("org.slf4j", "slf4j-api"): "2.0.19"}, libs)


if __name__ == "__main__":
    unittest.main()
