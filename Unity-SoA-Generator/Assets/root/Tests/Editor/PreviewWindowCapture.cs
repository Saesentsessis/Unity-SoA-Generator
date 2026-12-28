using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Saesentsessis.DOD.SoA.Editor.Tests
{
	/// <summary>
	/// Draws an <see cref="EditorWindow"/> at once and reads its picture back, in batch mode too.
	/// </summary>
	internal static class PreviewWindowCapture
	{
		private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

		/// <summary>
		/// Set it to a folder to get the tests' pictures as PNG files.
		/// </summary>
		private const string ImageFolderVariable = "SOA_TEST_IMAGE_DIR";

		public static void RequireGraphicsDevice()
		{
			if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
				Assert.Ignore("Drawing a window needs a graphics device (no -nographics).");
		}

		/// <summary>
		/// A layout and a repaint event. An exception in the window's OnGUI is logged, which fails the test.
		/// </summary>
		public static void Redraw(EditorWindow window)
		{
			MethodInfo repaint = typeof(EditorWindow).GetMethod("RepaintImmediately", AnyInstance, null, Type.EmptyTypes, null);
			Assert.IsNotNull(repaint, "this Unity version has no EditorWindow.RepaintImmediately");
			repaint.Invoke(window, null);
		}

		public static Color32[] Draw(EditorWindow window, string name)
		{
			// The first one creates the window's surface.
			Redraw(window);
			Redraw(window);

			object view = typeof(EditorWindow).GetField("m_Parent", AnyInstance)?.GetValue(window);
			MethodInfo grab = view?.GetType().GetMethod("GrabPixels", AnyInstance);
			Assert.IsNotNull(grab, "this Unity version has no GrabPixels");

			int width = Mathf.RoundToInt(window.position.width * EditorGUIUtility.pixelsPerPoint);
			int height = Mathf.RoundToInt(window.position.height * EditorGUIUtility.pixelsPerPoint);
			RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
			grab.Invoke(view, new object[] { target, new Rect(0f, 0f, width, height) });

			RenderTexture previous = RenderTexture.active;
			RenderTexture.active = target;
			var image = new Texture2D(width, height, TextureFormat.RGB24, false);
			image.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
			RenderTexture.active = previous;
			RenderTexture.ReleaseTemporary(target);

			Color32[] pixels = image.GetPixels32();

			// Pictures come upside down where textures start at the top.
			if (SystemInfo.graphicsUVStartsAtTop)
				for (int y = 0; y < height / 2; y++)
					for (int x = 0; x < width; x++)
					{
						int other = (height - 1 - y) * width + x;
						(pixels[y * width + x], pixels[other]) = (pixels[other], pixels[y * width + x]);
					}

			string folder = Environment.GetEnvironmentVariable(ImageFolderVariable);

			if (string.IsNullOrEmpty(folder) == false)
			{
				image.SetPixels32(pixels);
				Directory.CreateDirectory(folder);
				File.WriteAllBytes(Path.Combine(folder, $"{name}_{Application.unityVersion}.png"), image.EncodeToPNG());
			}

			UnityEngine.Object.DestroyImmediate(image);
			return pixels;
		}
	}
}
