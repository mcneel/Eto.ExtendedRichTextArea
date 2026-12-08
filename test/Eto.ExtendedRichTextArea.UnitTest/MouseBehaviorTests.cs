using System.Reflection;
using Eto.Drawing;
using Eto.Forms;
using Eto.ExtendedRichTextArea.Model;

namespace Eto.ExtendedRichTextArea.UnitTest;

public class MouseBehaviorTests : TestBase
{
	const string ThreeParagraphs = "alpha beta\ngamma delta epsilon\nzeta eta";
	const int IndexInDelta = 19;
	const int IndexInAlpha = 2;
	const int IndexInZeta = 33;

	static object GetPrivateField(object instance, string name)
	{
		var field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.That(field, Is.Not.Null, $"Expected private field '{name}' on {instance.GetType().Name}.");
		return field!.GetValue(instance)!;
	}

	static void Raise(ExtendedRichTextArea textArea, string handler, MouseEventArgs args)
	{
		var drawable = GetPrivateField(textArea, "_drawable");
		var mouse = GetPrivateField(drawable, "_mouse");
		var method = mouse.GetType().GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic);
		Assert.That(method, Is.Not.Null, $"Expected {handler} method.");
		method!.Invoke(mouse, new object?[] { drawable, args });
	}

	static MouseEventArgs Primary(PointF location) => new MouseEventArgs(MouseButtons.Primary, Keys.None, location);

	/// <summary>
	/// Presses the mouse button the way Eto raises it for the given click of a multi-click. The second click is a
	/// MouseDoubleClick, followed by a MouseDown when that isn't handled. For the clicks after it, macOS raises
	/// MouseDoubleClick again and the other platforms raise only MouseDown.
	/// </summary>
	static void Press(ExtendedRichTextArea textArea, PointF location, int click, bool repeatDoubleClick)
	{
		var args = Primary(location);
		if (click == 2 || (click > 2 && repeatDoubleClick))
			Raise(textArea, "TextArea_MouseDoubleClick", args);
		if (!args.Handled)
			Raise(textArea, "TextArea_MouseDown", args);
	}

	static void Release(ExtendedRichTextArea textArea, PointF location) => Raise(textArea, "TextArea_MouseUp", Primary(location));

	static void Move(ExtendedRichTextArea textArea, PointF location) => Raise(textArea, "TextArea_MouseMove", Primary(location));

	static void Click(ExtendedRichTextArea textArea, PointF location, int count, bool repeatDoubleClick)
	{
		for (int click = 1; click <= count; click++)
		{
			Press(textArea, location, click, repeatDoubleClick);
			Release(textArea, location);
		}
	}

	/// <summary>
	/// A point on the character at the index, or past the end of its line with a horizontal offset.
	/// </summary>
	static PointF PointAt(ExtendedRichTextArea textArea, int index, float offset = 1)
	{
		var point = textArea.Document.GetPointAt(index);
		Assert.That(point, Is.Not.Null, $"Expected a location for index {index}.");
		return new PointF(point!.Value.X + offset, point.Value.Y + 2);
	}

	static ExtendedRichTextArea CreateTextArea(string text)
	{
		var textArea = new ExtendedRichTextArea();
		textArea.Document.Text = text;
		return textArea;
	}

	[TestCase(false)]
	[TestCase(true)]
	public void DoubleClickShouldSelectWord(bool repeatDoubleClick)
	{
		var textArea = CreateTextArea(ThreeParagraphs);

		Click(textArea, PointAt(textArea, IndexInDelta), 2, repeatDoubleClick);

		Assert.That(textArea.SelectionText, Is.EqualTo("delta"));
	}

	[TestCase(false)]
	[TestCase(true)]
	public void TripleClickShouldSelectParagraph(bool repeatDoubleClick)
	{
		var textArea = CreateTextArea(ThreeParagraphs);

		Click(textArea, PointAt(textArea, IndexInDelta), 3, repeatDoubleClick);

		Assert.That(textArea.SelectionText, Is.EqualTo("gamma delta epsilon"));
	}

	[TestCase(false)]
	[TestCase(true)]
	public void FourthClickShouldKeepParagraphSelected(bool repeatDoubleClick)
	{
		var textArea = CreateTextArea(ThreeParagraphs);

		Click(textArea, PointAt(textArea, IndexInDelta), 4, repeatDoubleClick);

		Assert.That(textArea.SelectionText, Is.EqualTo("gamma delta epsilon"));
	}

	[TestCase(false)]
	[TestCase(true)]
	public void TripleClickPastEndOfLastLineShouldSelectParagraph(bool repeatDoubleClick)
	{
		// there is no word to select after the end of the text, so the double click isn't handled
		var textArea = CreateTextArea(ThreeParagraphs);

		Click(textArea, PointAt(textArea, textArea.Document.Length, 30), 3, repeatDoubleClick);

		Assert.That(textArea.SelectionText, Is.EqualTo("zeta eta"));
	}

	[TestCase(false)]
	[TestCase(true)]
	public void TripleClickShouldSelectAllLinesOfWrappedParagraph(bool repeatDoubleClick)
	{
		var textArea = CreateTextArea(ThreeParagraphs);
		var document = textArea.Document;
		document.WrapMode = WrapMode.Word;
		document.AvailableSize = new SizeF(document.GetPointAt(IndexInDelta)!.Value.X, 1000);
		Assert.That(document.EnumerateLines(0).Count(), Is.GreaterThan(3), "Precondition: the second paragraph should wrap.");

		Click(textArea, PointAt(textArea, IndexInDelta), 3, repeatDoubleClick);

		Assert.That(textArea.SelectionText, Is.EqualTo("gamma delta epsilon"));
	}

	[TestCase(false)]
	[TestCase(true)]
	public void TripleClickAndDragShouldSelectByParagraph(bool repeatDoubleClick)
	{
		var textArea = CreateTextArea(ThreeParagraphs);
		var location = PointAt(textArea, IndexInDelta);

		Click(textArea, location, 2, repeatDoubleClick);
		Press(textArea, location, 3, repeatDoubleClick);

		// the mouse rarely stays still while the button is down
		Move(textArea, new PointF(location.X + 1, location.Y));
		Assert.That(textArea.SelectionText, Is.EqualTo("gamma delta epsilon"));

		Move(textArea, PointAt(textArea, IndexInZeta));
		Assert.That(textArea.SelectionText, Is.EqualTo("gamma delta epsilon\nzeta eta"));

		Move(textArea, PointAt(textArea, IndexInAlpha));
		Assert.That(textArea.SelectionText, Is.EqualTo("alpha beta\ngamma delta epsilon"));

		Move(textArea, location);
		Release(textArea, location);
		Assert.That(textArea.SelectionText, Is.EqualTo("gamma delta epsilon"));
	}

	[Test]
	public void ClickElsewhereAfterDoubleClickShouldMoveCaret()
	{
		var textArea = CreateTextArea(ThreeParagraphs);

		Click(textArea, PointAt(textArea, IndexInDelta), 2, false);
		Click(textArea, PointAt(textArea, IndexInZeta), 1, false);

		Assert.That(textArea.SelectionText, Is.Empty);
		Assert.That(textArea.CaretIndex, Is.EqualTo(IndexInZeta));
	}

	[TestCase(false)]
	[TestCase(true)]
	public void DoubleClickElsewhereAfterDoubleClickShouldSelectWord(bool repeatDoubleClick)
	{
		var textArea = CreateTextArea(ThreeParagraphs);

		Click(textArea, PointAt(textArea, IndexInDelta), 2, repeatDoubleClick);
		Click(textArea, PointAt(textArea, IndexInZeta), 2, repeatDoubleClick);

		Assert.That(textArea.SelectionText, Is.EqualTo("zeta"));
	}
}
