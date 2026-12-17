#!/usr/bin/env -S python3 -I
"""
Updates the Java modules of src/AspNetCore.IgniteServer/JavaLibs.props after a version change (e.g., IgniteVersion in
Directory.Packages.props): the Ignite modules listed there are kept, and the other entries are derived again from
their Maven POMs (which list every compile and runtime dependency, with its version), without the jars the Apache.Ignite
NuGet package ships (build/output/libs of its .nupkg, from nuget.org): a jar in both would be published twice to libs/.
The dependencies of the package's own Ignite modules (e.g., ignite-calcite, since 2.19.0) that it does not ship are
added too: the 2.19.0-rc0 package shipped ignite-calcite without most of them, and no node could start.
APACHE_IGNITE_NUPKG names a local .nupkg to read instead (e.g., that of a release candidate). An entry with an
Override attribute (its reason) keeps its version instead of the one the POMs declare (e.g., a fixed vulnerability),
as long as that is older: the override is dropped once Ignite declares the same version or a newer one.
Every jar is downloaded from Maven Central and its SHA-256 written back. Review the diff before committing: a hash
change without a version change means the artifact changed upstream. Run it with python3 (isolated mode: -I).
"""
import hashlib, io, os, re, sys, urllib.error, urllib.request, zipfile, xml.etree.ElementTree as ET
from pathlib import Path

IGNITE = "org.apache.ignite"
NS = {"m": "http://maven.apache.org/POM/4.0.0"}
NUGET = "https://api.nuget.org/v3-flatcontainer/apache.ignite"
# seconds without an answer from Maven Central (or nuget.org) before a download fails (rather than hangs)
TIMEOUT = 60
ENTRY = re.compile(
    r'^[ \t]*<JavaLib Include="([^":]+):([^"]+)" Version="([^"]+)" Sha256="([0-9a-f]{64})"(?: Override="([^"]*)")?/>\n',
    re.M)


def url(repository, group, artifact, version, extension):
    return f"{repository}/{group.replace('.', '/')}/{artifact}/{version}/{artifact}-{version}.{extension}"


def dependencies(repository, module, ignite_version):
    """The compile and runtime dependencies (group, artifact, version) of an Ignite module."""
    with urllib.request.urlopen(url(repository, IGNITE, module, ignite_version, "pom"), timeout=TIMEOUT) as response:
        pom = ET.fromstring(response.read())
    for dependency in pom.findall("m:dependencies/m:dependency", NS):
        def text(name):
            return dependency.findtext(f"m:{name}", namespaces=NS)

        if (text("scope") or "compile") in ("compile", "runtime") and text("optional") != "true":
            yield text("groupId"), text("artifactId"), text("version")


def version_key(version):
    # numbers as numbers, and a number before text where they differ (so that any two versions compare)
    return [(0, int(part), "") if part.isdigit() else (1, 0, part) for part in re.split(r"[.-]", version)]


def read_package(ignite_version):
    """The Apache.Ignite .nupkg of this version: the file APACHE_IGNITE_NUPKG names, otherwise the one on nuget.org."""
    if os.environ.get("APACHE_IGNITE_NUPKG"):
        return Path(os.environ["APACHE_IGNITE_NUPKG"]).read_bytes()
    try:
        with urllib.request.urlopen(f"{NUGET}/{ignite_version}/apache.ignite.{ignite_version}.nupkg",
                                    timeout=TIMEOUT) as response:
            return response.read()
    except urllib.error.HTTPError as error:
        if error.code == 404:
            sys.exit(f"Apache.Ignite {ignite_version} is not on nuget.org: set APACHE_IGNITE_NUPKG to its .nupkg")
        raise


def package_jars(nupkg):
    """The file names of the jars an Apache.Ignite package (the bytes of its .nupkg) copies to libs/."""
    with zipfile.ZipFile(io.BytesIO(nupkg)) as archive:
        return [name.rsplit("/", 1)[1] for name in archive.namelist()
                if name.startswith("build/output/libs/") and name.endswith(".jar")]


def ships(jars, artifact):
    """Whether one of the jars is the artifact, in any version (e.g., guava-33.7.2-jre.jar is guava)."""
    return any(jar.startswith(f"{artifact}-") and jar[len(artifact) + 1:][:1].isdigit() for jar in jars)


def packaged_modules(jars, ignite_version):
    """The Ignite modules of this version among the jars (e.g., ignite-core for ignite-core-2.19.0.jar)."""
    suffix = f"-{ignite_version}.jar"
    return sorted(jar[:-len(suffix)] for jar in jars if jar.startswith("ignite-") and jar.endswith(suffix))


def split_packaged(declared, jars, core_declared):
    """Splits the dependencies (group, artifact, version) that the package's modules declare into the (group, artifact)
    pairs the package covers and the dependencies it lacks. A jar it ships covers its artifact in any version, and what
    ignite-core declares (core_declared) counts as covered, as the package is built to run it: its Ignite modules are
    inside its jar (ignite-commons and the others, since 2.19.0), and JetBrains' annotations are not needed at run
    time."""
    covered, unshipped = set(), []
    for group, artifact, version in declared:
        if ships(jars, artifact) or (group, artifact) in core_declared:
            covered.add((group, artifact))
        elif (group, artifact, version) not in unshipped:
            unshipped.append((group, artifact, version))
    return covered, unshipped


def require(libs, group, artifact, version):
    """Adds a dependency to libs; where two versions are required, the newest one."""
    if (group, artifact) in libs and libs[(group, artifact)] != version:
        newest = max(version, libs[(group, artifact)], key=version_key)
        print(f"WARNING   {group}:{artifact}: {libs[(group, artifact)]} and {version} required, {newest} used")
        libs[(group, artifact)] = newest
    else:
        libs[(group, artifact)] = version


def main():
    root = Path(__file__).resolve().parent.parent
    props_path = f"{root}/src/AspNetCore.IgniteServer/JavaLibs.props"
    packages = open(f"{root}/Directory.Packages.props").read()
    ignite_version = re.search(r"<IgniteVersion>([^<]+)</IgniteVersion>", packages).group(1)
    props = open(props_path).read()
    repository = re.search(r"<JavaLibsMavenRepositoryUrl>([^<]+)</JavaLibsMavenRepositoryUrl>", props).group(1)

    # what the package ships, and what its modules need beyond that
    jars = package_jars(read_package(ignite_version))
    modules = packaged_modules(jars, ignite_version)
    module_deps = {module: list(dependencies(repository, module, ignite_version)) for module in modules}
    core_declared = {(group, artifact) for group, artifact, _ in module_deps.get("ignite-core", [])}
    covered, unshipped = split_packaged([dep for module in modules for dep in module_deps[module]], jars, core_declared)
    covered |= {(IGNITE, module) for module in modules}
    for group, artifact, version in unshipped:
        print(f"UNSHIPPED {group}:{artifact}:{version}: a module of the package needs it, the package lacks it")

    previous = {(group, artifact): (version, sha256) for group, artifact, version, sha256, _ in ENTRY.findall(props)}
    overrides = {(group, artifact): (version, reason)
                 for group, artifact, version, _, reason in ENTRY.findall(props) if reason}
    # the Ignite modules listed here and those the package lacks, with their dependencies, then the other jars it lacks
    libs = {}
    pending = [artifact for group, artifact in previous if group == IGNITE]
    pending += [artifact for group, artifact, _ in unshipped if group == IGNITE]
    while pending:
        module = pending.pop()
        if (IGNITE, module) in libs:
            continue
        libs[(IGNITE, module)] = ignite_version
        for group, artifact, version in dependencies(repository, module, ignite_version):
            if (group, artifact) in covered:
                continue
            if group == IGNITE:
                pending.append(artifact)
            else:
                require(libs, group, artifact, version)
    for group, artifact, version in unshipped:
        if group != IGNITE:
            require(libs, group, artifact, version)

    lines = []
    for (group, artifact), (version, reason) in list(overrides.items()):
        declared = libs.get((group, artifact))
        if declared is None:
            print(f"DROPPED   {group}:{artifact}: no longer a dependency (or the package has it), "
                  "so its override is gone")
            del overrides[(group, artifact)]
        elif version_key(declared) >= version_key(version):
            print(f"DROPPED   {group}:{artifact}: Ignite declares {declared}, so the override of {version} is gone")
            del overrides[(group, artifact)]
        else:
            print(f"OVERRIDE  {group}:{artifact}: {version} instead of {declared} ({reason})")
            libs[(group, artifact)] = version

    for (group, artifact), version in sorted(libs.items(), key=lambda item: (item[0][1], item[0][0])):
        with urllib.request.urlopen(url(repository, group, artifact, version, "jar"), timeout=TIMEOUT) as response:
            sha256 = hashlib.sha256(response.read()).hexdigest()
        old_version, old_sha256 = previous.get((group, artifact), (None, None))
        old_version = old_version and old_version.replace("$(IgniteVersion)", ignite_version)
        status = ("ADDED    " if old_version is None else "VERSION  " if old_version != version
                  else "UPDATED  " if old_sha256 != sha256 else "unchanged")
        print(f"{status} {group}:{artifact}:{version}")
        shown = "$(IgniteVersion)" if group == IGNITE else version
        override = f' Override="{overrides[(group, artifact)][1]}"' if (group, artifact) in overrides else ""
        lines.append(f'        <JavaLib Include="{group}:{artifact}" Version="{shown}" Sha256="{sha256}"{override}/>\n')
    for group, artifact in sorted(set(previous) - set(libs)):
        print(f"REMOVED   {group}:{artifact}")

    # the entries are one block: it is replaced as a whole
    first = ENTRY.search(props)
    block = re.compile(r"(?:" + ENTRY.pattern.lstrip("^") + r")+", re.M).search(props, first.start())
    open(props_path, "w").write(props[:block.start()] + "".join(lines) + props[block.end():])


if __name__ == "__main__":
    main()
