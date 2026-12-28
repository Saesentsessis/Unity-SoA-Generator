using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.DOD.SoA.Editor.Tests
{
	public class GeneratedScriptsPreviewWindowTests
	{
		private const string MenuPath = "Window/Saesentsessis/SoA Preview Window";

		private GeneratedScriptsPreviewWindow _window;

		[SetUp]
		public void SetUp() => _window = ScriptableObject.CreateInstance<GeneratedScriptsPreviewWindow>();

		[TearDown]
		public void TearDown()
		{
			foreach (GeneratedScriptsPreviewWindow window in Resources.FindObjectsOfTypeAll<GeneratedScriptsPreviewWindow>())
				Object.DestroyImmediate(window);
		}

		[Test]
		public void MenuItem_OpensTheWindow()
		{
			PreviewWindowCapture.RequireGraphicsDevice();
			TearDown();

			Assert.IsTrue(EditorApplication.ExecuteMenuItem(MenuPath));

			GeneratedScriptsPreviewWindow window = Resources.FindObjectsOfTypeAll<GeneratedScriptsPreviewWindow>().Single();
			Assert.AreEqual("SoA Preview", window.titleContent.text);
			window.Close();
		}

		[Test]
		public void Entries_AreSortedAndHaveEveryTaggedStruct()
		{
			string[] names = _window.Entries.Select(entry => entry.StructName).ToArray();

			CollectionAssert.IsSubsetOf(new[] { nameof(PreviewNativeStruct), nameof(PreviewRenamedStruct) }, names);
			CollectionAssert.AreEqual(names.OrderBy(name => name, System.StringComparer.Ordinal), names);
		}

		[Test]
		public void Entry_ShowsTheContainersNumbers([Values(1, 100, 1024)] int capacity)
		{
			_window.SampleCapacity = capacity;

			GeneratedScriptsPreviewWindow.StructEntry entry = EntryOf<PreviewNativeStruct>();
			using var container = new UnsafePreviewNativeStructSoA(capacity, Allocator.Persistent);

			Assert.IsTrue(entry.UnsafeFound);
			Assert.AreEqual(typeof(UnsafePreviewNativeStructSoA).FullName, entry.UnsafeFullName);
			Assert.AreEqual("12 bytes", entry.ElementSizeText);
			Assert.AreEqual("2", entry.FlagCountText);
			Assert.AreEqual($"Byte Size @ {capacity}", entry.ByteSizeLabel);
			Assert.AreEqual(container.ByteSize.ToString("N0") + " bytes", entry.ByteSizeText);
		}

		[Test]
		public void Entry_WithASizeOnlyKnownAtRuntime_ShowsIt()
		{
			GeneratedScriptsPreviewWindow.StructEntry entry = EntryOf<PreviewRuntimeSizedStruct>();

			Assert.AreEqual("20 bytes", entry.ElementSizeText);
			Assert.AreEqual("0 bytes", entry.PaddingWasteText);
		}

		[Test]
		public void Entry_BitPackingWaste_IsWhatTheFlagsDontUse()
		{
			_window.SampleCapacity = 100;

			// Two flags with 128 bits for 100 elements: 56 bits. 12 bytes * 100 end on a multiple of 8: no gap.
			Assert.AreEqual("7 bytes", EntryOf<PreviewNativeStruct>().BitPackWasteText);
			Assert.AreEqual("0 bytes", EntryOf<PreviewRenamedStruct>().BitPackWasteText);
		}

		[Test]
		public void Entry_Badges_FollowTheAttribute()
		{
			CollectionAssert.AreEqual(new[] { true, true, true, true }, EntryOf<PreviewNativeStruct>().Badges.Select(badge => badge.Enabled));
			CollectionAssert.AreEqual(new[] { false, false, false, false }, EntryOf<PreviewRenamedStruct>().Badges.Select(badge => badge.Enabled));
		}

		[Test]
		public void Entry_NativeStatus_SaysWhetherItWasGenerated()
		{
			Assert.IsTrue(EntryOf<PreviewNativeStruct>().NativeExists);
			Assert.AreEqual("Exists: NativePreviewNativeStructSoA", EntryOf<PreviewNativeStruct>().NativeStatusText);
			Assert.IsFalse(EntryOf<PreviewRenamedStruct>().NativeExists);
			Assert.AreEqual("Not generated", EntryOf<PreviewRenamedStruct>().NativeStatusText);
		}

		[Test]
		public void Entry_OfARenamedContainer_IsFound()
		{
			GeneratedScriptsPreviewWindow.StructEntry entry = EntryOf<PreviewRenamedStruct>();

			Assert.IsTrue(entry.UnsafeFound);
			Assert.AreEqual(typeof(Renamed.UnsafeRenamedPreviewSoA).FullName, entry.UnsafeFullName);
		}

		[Test]
		public void SampleCapacity_BelowOne_IsOne([Values(0, -5)] int capacity)
		{
			_window.SampleCapacity = capacity;

			Assert.AreEqual(1, _window.SampleCapacity);
			Assert.AreEqual("Byte Size @ 1", EntryOf<PreviewNativeStruct>().ByteSizeLabel);
		}

		[Test]
		public void ResolveScript_FindsTheFileThatDeclaresTheStruct()
		{
			MonoScript script = GeneratedScriptsPreviewWindow.ResolveScript(typeof(PreviewRenamedStruct));

			Assert.IsNotNull(script);
			StringAssert.Contains("struct " + nameof(PreviewRenamedStruct), script.text);
		}

		[Test]
		public void Draw_Expanded_DiffersFromCollapsed()
		{
			Show(620f, 700f);
			Color32[] collapsed = PreviewWindowCapture.Draw(_window, "Collapsed");

			foreach (GeneratedScriptsPreviewWindow.StructEntry entry in _window.Entries)
				_window.SetExpanded(entry.StructKey, true);

			Color32[] expanded = PreviewWindowCapture.Draw(_window, "Expanded");

			Assert.Greater(new HashSet<Color32>(collapsed).Count, 8, "the window's picture is empty");
			Assert.Greater(Difference(collapsed, expanded), 0.02f);
		}

		[Test]
		public void Draw_AtTheSmallestSize_KeepsRoomForTheTexts()
		{
			Assert.GreaterOrEqual(_window.minSize.x, 520f);
			Show(_window.minSize.x, _window.minSize.y);

			Color32[] pixels = PreviewWindowCapture.Draw(_window, "Smallest");

			Assert.Greater(new HashSet<Color32>(pixels).Count, 8, "the window's picture is empty");
		}

		[Test]
		public void Draw_SelectButton_HasAnIcon()
		{
			Show(620f, 700f);
			Color32[] pixels = PreviewWindowCapture.Draw(_window, "Collapsed");

			// The first entry's button, without its border: the scrollbar would move it, but the window is high enough.
			float scale = EditorGUIUtility.pixelsPerPoint;
			int width = Mathf.RoundToInt(620f * scale);
			int height = pixels.Length / width;
			var button = new RectInt(Mathf.RoundToInt(590f * scale), Mathf.RoundToInt((EditorStyles.toolbar.fixedHeight + 13f) * scale),
				Mathf.RoundToInt(14f * scale), Mathf.RoundToInt(12f * scale));
			var colors = new HashSet<Color32>();

			for (int y = button.yMin; y < button.yMax; y++)
				for (int x = button.xMin; x < button.xMax; x++)
					colors.Add(pixels[(height - 1 - y) * width + x]);

			Assert.Greater(colors.Count, 4, "nothing is drawn on the button");
		}

		[Test]
		public void Click_OnAHeader_ExpandsAndCollapsesTheEntry()
		{
			Show(620f, 700f);
			PreviewWindowCapture.Redraw(_window);
			string key = _window.Entries[0].StructKey;
			var header = new Vector2(60f, EditorStyles.toolbar.fixedHeight + 18f);

			Click(header);
			Assert.IsTrue(_window.IsExpanded(key));

			Click(header);
			Assert.IsFalse(_window.IsExpanded(key));
		}

		private GeneratedScriptsPreviewWindow.StructEntry EntryOf<T>() =>
			_window.Entries.Single(entry => entry.StructType == typeof(T));

		private void Show(float width, float height)
		{
			PreviewWindowCapture.RequireGraphicsDevice();
			_window.position = new Rect(50f, 50f, width, height);
			_window.ShowPopup();
			_window.position = new Rect(50f, 50f, width, height);
			_window.Focus();
		}

		private void Click(Vector2 position)
		{
			_window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = position });
			_window.SendEvent(new Event { type = EventType.MouseUp, button = 0, clickCount = 1, mousePosition = position });
			PreviewWindowCapture.Redraw(_window);
		}

		private static float Difference(Color32[] first, Color32[] second)
		{
			Assert.AreEqual(first.Length, second.Length);
			int count = 0;

			for (int i = 0; i < first.Length; i++)
				if (Mathf.Abs(first[i].r - second[i].r) + Mathf.Abs(first[i].g - second[i].g) + Mathf.Abs(first[i].b - second[i].b) > 12)
					count++;

			return (float)count / first.Length;
		}
	}
}
