/*
┌────────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                       │
│  Repository: GitHub (https://github.com/IvanMurzak/Unity-Package-Template) │
│  Copyright (c) 2025 Ivan Murzak                                            │
│  Licensed under the MIT License.                                           │
│  See the LICENSE file in the project root for more information.            │
└────────────────────────────────────────────────────────────────────────────┘
*/
#nullable enable
using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Linq;

namespace Saesentsessis.DOD.SoA.Generator.Installer
{
    public static class PackageExporter
    {
        const string PackagePath = "Assets/Unity SoA Generator Installer";

        public static void ExportPackage()
        {
            var outputPath = "build/Unity-SoA-Generator-Installer.unitypackage";

            // Ensure build directory exists
            var buildDir = Path.GetDirectoryName(outputPath);
            if (!Directory.Exists(buildDir))
            {
                Directory.CreateDirectory(buildDir);
            }

            // Export the package
            AssetDatabase.ExportPackage(GetExportedPaths(), outputPath, ExportPackageOptions.Default);

            Debug.Log($"Package exported to: {outputPath}");
        }

        /// <summary>
        /// Everything but the tests. Without the Unity Test Framework they don't compile, and then Unity doesn't run the installer.
        /// </summary>
        internal static string[] GetExportedPaths()
        {
            const string testsPath = PackagePath + "/Tests";

            return AssetDatabase.FindAssets(string.Empty, new[] { PackagePath })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path != testsPath && !path.StartsWith(testsPath + "/", StringComparison.Ordinal))
                .Distinct()
                .ToArray();
        }
    }
}