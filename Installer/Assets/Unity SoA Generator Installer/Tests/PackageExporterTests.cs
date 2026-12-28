/*
┌────────────────────────────────────────────────────────────────────────────┐
│  Author: Saesentsessis (https://github.com/Saesentsessis)                  │
│  Repository: GitHub (https://github.com/Saesentsessis/Unity-Package-Template) │
│  Copyright (c) 2025–2026 Saesentsessis                                     │
│  Licensed under the MIT License.                                           │
│  See the LICENSE file in the project root for more information.            │
└────────────────────────────────────────────────────────────────────────────┘
*/
using System.Linq;
using NUnit.Framework;

namespace Saesentsessis.DOD.SoA.Generator.Installer.Tests
{
    public class PackageExporterTests
    {
        const string PackagePath = "Assets/Unity SoA Generator Installer/";

        [Test]
        public void ExportedPaths_AreTheInstallerWithoutItsTests()
        {
            var paths = PackageExporter.GetExportedPaths();

            CollectionAssert.IsSubsetOf(
                new[] { "Installer.cs", "Installer.Manifest.cs", "SimpleJSON.cs", "Saesentsessis.Unity-SoA-Generator.Installer.asmdef" }.Select(name => PackagePath + name), paths);
            Assert.IsEmpty(paths.Where(path => path.StartsWith(PackagePath + "Tests")));
        }
    }
}
