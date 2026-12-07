using Eto.Drawing;
using Eto.Forms;
using Eto.ExtendedRichTextArea.Model;

namespace Eto.ExtendedRichTextArea.UnitTest;

public class WrapTests : TestBase
{
	const string Pangram = "THE QUICK BROWN FOX JUMPS OVER THE LAZY DOG. PACK MY BOX WITH FIVE DOZEN LIQUOR JUGS";

	// The same sentence split into formatting runs in different places. Bold text is a separate inline element.
	static readonly (string text, bool bold)[] OneRun = { ("PIPE TOP WITH STANCHIONS AND STIFFENING TBC", false) };
	static readonly (string text, bool bold)[] WordStartsARun = { ("PIPE TOP WITH ", false), ("STANCHIONS", true), (" AND STIFFENING TBC", false) };
	static readonly (string text, bool bold)[] WordSpansTwoRuns = { ("PIPE TOP WITH STAN", false), ("CHIONS", true), (" AND STIFFENING TBC", false) };
	static readonly (string text, bool bold)[] WordSpansThreeRuns = { ("PIPE TOP WITH ST", false), ("ANCHI", true), ("ONS AND STIFFENING TBC", false) };
	static readonly (string text, bool bold)[] WordAfterATab = { ("PIPE\tTOP WITH\tSTAN", false), ("CHIONS", true), (" AND\tSTIFFENING TBC", false) };

	static readonly (string text, bool bold)[][] Sentences = { OneRun, WordStartsARun, WordSpansTwoRuns, WordSpansThreeRuns, WordAfterATab };

	Document CreateDocument(WrapMode wrapMode, params (string text, bool bold)[] runs)
	{
		var document = new Document { WrapMode = wrapMode };
		document.DefaultFont = new Font(ArialFontFamily, 9);
		foreach (var run in runs)
			document.InsertText(document.Length, run.text, new Attributes { Bold = run.bold });
		return document;
	}

	readonly Dictionary<(string text, bool bold), float> _runWidths = new();

	/// <summary>
	/// Width of the runs on a single line.
	/// </summary>
	float NaturalWidth(params (string text, bool bold)[] runs)
	{
		if (runs.Length != 1)
			return CreateDocument(WrapMode.None, runs).Size.Width;
		if (!_runWidths.TryGetValue(runs[0], out var width))
			_runWidths[runs[0]] = width = CreateDocument(WrapMode.None, runs).Size.Width;
		return width;
	}

	/// <summary>
	/// Checks that a chunk of text is as wide as its text, so that its bounds can be trusted.
	/// </summary>
	void AssertChunkIsAsWideAsItsText(Chunk chunk, string context)
	{
		if (chunk.Text == "\t")
			return; // as wide as the gap to the next tab stop
		var bold = chunk.Element.Attributes?.Bold == true;
		var width = NaturalWidth((chunk.Text, bold));
		if (chunk.Text.Trim().Length == 0)
		{
			// a space that does not fit at the end of a line only gets the room that is left
			Assert.That(chunk.Bounds.Width, Is.LessThanOrEqualTo(width + 0.5f), $"Chunk [{chunk.Text}] should not be wider than its text. {context}");
			return;
		}
		Assert.That(chunk.Bounds.Width, Is.EqualTo(width).Within(0.5f), $"Chunk [{chunk.Text}] should be as wide as its text. {context}");
	}

	/// <summary>
	/// Narrowest width at which every word of the runs still fits on a line of its own.
	/// </summary>
	float WidthOfWidestWord(params (string text, bool bold)[] runs)
	{
		var words = string.Concat(runs.Select(r => r.text)).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
		// bold is the widest any part of a word can be, and the layout keeps 2 pixels free on the right
		return (float)Math.Ceiling(words.Max(word => NaturalWidth((word, true)))) + 4;
	}

	static List<Line> Layout(Document document, float width)
	{
		document.AvailableSize = new SizeF(width, 1000);
		return document.EnumerateLines(0).ToList();
	}

	static List<string> LineTexts(Document document, IEnumerable<Line> lines)
	{
		var text = document.Text;
		return lines.Select(line => text.Substring(line.Start, line.Length)).ToList();
	}

	static string Describe(IEnumerable<string> lines) => string.Join(" / ", lines.Select(line => "[" + line.Replace("\t", "\\t") + "]"));

	/// <summary>
	/// Widths from <paramref name="from"/> to <paramref name="to"/>, close enough together to hit the wrap in most places of the text.
	/// </summary>
	static IEnumerable<float> Widths(float from, float to)
	{
		for (var width = from; width <= to; width += 3)
			yield return width;
	}

	static void AssertNoLineEndsInsideAWord(Document document, float width)
	{
		var lines = LineTexts(document, Layout(document, width));
		Assert.That(string.Concat(lines), Is.EqualTo(document.Text), $"Width {width}: the lines should hold the whole text, in order.");
		for (int i = 0; i + 1 < lines.Count; i++)
		{
			Assert.That(lines[i], Is.Not.Empty, $"Width {width}: line {i} is empty: {Describe(lines)}");
			Assert.That(lines[i + 1], Is.Not.Empty, $"Width {width}: line {i + 1} is empty: {Describe(lines)}");
			// a tab that does not fit goes to the start of the next line, which is not inside a word either
			Assert.That(char.IsWhiteSpace(lines[i][^1]) || char.IsWhiteSpace(lines[i + 1][0]), Is.True, $"Width {width}: line {i} ends inside a word: {Describe(lines)}");
		}
	}

	[Test]
	public void WordWrapShouldWrapAtSpaces()
	{
		var document = CreateDocument(WrapMode.Word, (Pangram, false));
		var lineCounts = new HashSet<int>();

		foreach (var width in Widths(WidthOfWidestWord((Pangram, false)), NaturalWidth((Pangram, false)) + 10))
		{
			AssertNoLineEndsInsideAWord(document, width);
			lineCounts.Add(Layout(document, width).Count);
		}

		Assert.That(lineCounts, Does.Contain(1), "The text should fit on one line at its natural width.");
		Assert.That(lineCounts.Count, Is.GreaterThan(2), "The text should wrap to more lines as the width shrinks.");
	}

	[Test]
	public void CharacterWrapShouldWrapInsideWords()
	{
		// Character mode fills each line, so at some width a line has to end inside a word.
		var document = CreateDocument(WrapMode.Character, (Pangram, false));
		var endsInsideAWord = false;

		foreach (var width in Widths(WidthOfWidestWord((Pangram, false)), NaturalWidth((Pangram, false))))
		{
			var lines = LineTexts(document, Layout(document, width));
			Assert.That(string.Concat(lines), Is.EqualTo(document.Text), $"Width {width}: the lines should hold the whole text, in order.");
			for (int i = 0; i + 1 < lines.Count; i++)
				endsInsideAWord |= !char.IsWhiteSpace(lines[i][^1]) && !char.IsWhiteSpace(lines[i + 1][0]);
		}

		Assert.That(endsInsideAWord, Is.True);
	}

	[Test]
	public void WordWrapShouldKeepAWordThatStartsARunTogether()
	{
		// "STANCHIONS" is bold, so it is a run of its own that starts in the middle of the line.
		var document = CreateDocument(WrapMode.Word, WordStartsARun);

		foreach (var width in Widths(WidthOfWidestWord(WordStartsARun), NaturalWidth(WordStartsARun) + 10))
			AssertNoLineEndsInsideAWord(document, width);
	}

	[Test]
	public void WordWrapShouldKeepAWordThatSpansRunsTogether()
	{
		// Only part of "STANCHIONS" is bold, so the word is spread over two or three runs. When its
		// end does not fit, the part that is already on the line has to move down with it.
		foreach (var runs in new[] { WordSpansTwoRuns, WordSpansThreeRuns })
		{
			var document = CreateDocument(WrapMode.Word, runs);

			foreach (var width in Widths(WidthOfWidestWord(runs), NaturalWidth(runs) + 10))
				AssertNoLineEndsInsideAWord(document, width);
		}
	}

	[Test]
	public void WordWrapShouldKeepAWordAfterATabTogether()
	{
		var document = CreateDocument(WrapMode.Word, WordAfterATab);

		// A tab can push a word out further than its own width, so start a bit wider.
		foreach (var width in Widths(WidthOfWidestWord(WordAfterATab) + 40, NaturalWidth(WordAfterATab) + 10))
			AssertNoLineEndsInsideAWord(document, width);
	}

	static readonly string LongWord = new string('B', 60);

	static readonly (string text, bool bold)[][] LongWords =
	{
		// a word wider than the line, after a short word
		new[] { ("NOTE " + LongWord + " CCC DDD EEE FFF GGG HHH", false) },
		// at the start of the text
		new[] { (LongWord + " CCC DDD EEE FFF GGG HHH", false) },
		// at the start of a run
		new[] { ("NOTE ", false), (LongWord, true), (" CCC DDD EEE FFF GGG HHH", false) },
		// spread over two runs
		new[] { ("NOTE " + LongWord.Substring(30), false), (LongWord.Substring(30), true), (" CCC DDD EEE FFF GGG HHH", false) },
		// a path
		new[] { ("SEE C:/Projects/Drawings/Structure/GENERAL_ARRANGEMENT_REV_C.pdf FOR DETAILS OF THE STANCHIONS", false) },
		// text without spaces after a word
		new[] { ("NOTE \u8fd9\u662f\u4e00\u4e2a\u5f88\u957f\u7684\u6ca1\u6709\u7a7a\u683c\u7684\u4e2d\u6587\u53e5\u5b50\u7528\u6765\u6d4b\u8bd5\u6587\u672c\u6362\u884c\u7684\u884c\u4e3a\u662f\u5426\u6b63\u786e", false) },
	};

	[Test]
	public void WordWrapShouldSplitAWordThatIsWiderThanTheLine()
	{
		foreach (var runs in LongWords)
		{
			var document = CreateDocument(WrapMode.Word, runs);
			var widthOfShortWords = WidthOfWidestWord(("NOTE STANCHIONS", false));

			foreach (var width in Widths(widthOfShortWords, widthOfShortWords + 120))
			{
				var lines = Layout(document, width);
				var texts = LineTexts(document, lines);
				Assert.That(string.Concat(texts), Is.EqualTo(document.Text), $"Width {width}: the lines should hold the whole text, in order.");

				// The long word has to be split so that nothing runs past the right edge.
				foreach (var line in lines)
				{
					foreach (var chunk in line)
					{
						AssertChunkIsAsWideAsItsText(chunk, $"Width {width}: {Describe(texts)}");
						Assert.That(chunk.Bounds.Right, Is.LessThanOrEqualTo(width + 0.01f), $"Width {width}: a line runs past the right edge: {Describe(texts)}");
					}
				}

				// Only the long word may be cut, the short words fit.
				var text = document.Text;
				foreach (var line in lines.Take(lines.Count - 1))
				{
					var wordStart = line.End;
					while (wordStart > 0 && !char.IsWhiteSpace(text[wordStart - 1]))
						wordStart--;
					var wordEnd = line.End;
					while (wordEnd < text.Length && !char.IsWhiteSpace(text[wordEnd]))
						wordEnd++;
					if (wordStart == line.End || wordEnd == line.End)
						continue; // the line ends between words
					Assert.That(wordEnd - wordStart, Is.GreaterThan(20), $"Width {width}: a line ends inside the short word '{text.Substring(wordStart, wordEnd - wordStart)}': {Describe(texts)}");
				}
			}
		}
	}

	[Test]
	public void WrapShouldNotPlaceACharacterThatDoesNotFit()
	{
		// Leave less room after the first run than a single character of the bold word needs.
		var width = (float)Math.Ceiling(NaturalWidth(("PIPE TOP WITH ", false))) + 4;

		foreach (var wrapMode in new[] { WrapMode.Character, WrapMode.Word })
		{
			var document = CreateDocument(wrapMode, WordStartsARun);
			var lines = LineTexts(document, Layout(document, width));

			Assert.That(lines[0], Is.EqualTo("PIPE TOP WITH "), $"{wrapMode}: {Describe(lines)}");
		}
	}

	[Test]
	public void TextThatWrapsBeforeATabShouldNotGetATabOfItsOwn()
	{
		// One run: the text before the tab is too long for a line.
		var runs = new[] { ("PIPE TOP WITH STANCHIONS\tAND STIFFENING TBC", false) };

		foreach (var wrapMode in new[] { WrapMode.Character, WrapMode.Word })
		{
			var document = CreateDocument(wrapMode, runs);

			foreach (var width in Widths(WidthOfWidestWord(runs) + 40, NaturalWidth(("PIPE TOP WITH STANCHIONS", false))))
			{
				var lines = Layout(document, width);
				var context = $"{wrapMode}, width {width}: {Describe(LineTexts(document, lines))}";

				Assert.That(lines.Count, Is.GreaterThan(1), context);
				Assert.That(string.Concat(LineTexts(document, lines)), Is.EqualTo(document.Text), context);
				foreach (var chunk in lines.SelectMany(line => line))
					AssertChunkIsAsWideAsItsText(chunk, context);
			}
		}
	}

	[Test]
	public void TextThatWrapsBeforeASoftBreakShouldKeepAllItsCharacters()
	{
		const char softBreak = '\u2028';
		var runs = new[] { ($"PIPE TOP WITH STANCHIONS{softBreak}AND STIFFENING TBC", false) };
		var width = (float)Math.Ceiling(NaturalWidth(("PIPE TOP WITH STANCH", false)));

		var word = CreateDocument(WrapMode.Word, runs);
		Assert.That(LineTexts(word, Layout(word, width)), Is.EqualTo(new[] { "PIPE TOP WITH ", "STANCHIONS", "AND STIFFENING TBC" }));

		var character = CreateDocument(WrapMode.Character, runs);
		var lines = LineTexts(character, Layout(character, width));
		Assert.That(lines.Count, Is.EqualTo(3), Describe(lines));
		Assert.That(lines[0] + lines[1], Is.EqualTo("PIPE TOP WITH STANCHIONS"), Describe(lines));
		Assert.That(lines[2], Is.EqualTo("AND STIFFENING TBC"), Describe(lines));
	}

	[Test]
	public void ASpaceThatDoesNotFitShouldNotMakeTheDocumentWider()
	{
		// The run after the bold word starts with a space. When the bold word ends at the right edge,
		// the space stays on that line, and the document must not get wider than the available width.
		var document = CreateDocument(WrapMode.Word, WordStartsARun);
		var widthOfFirstLine = NaturalWidth(("PIPE TOP WITH ", false)) + NaturalWidth(("STANCHIONS", true));
		var spaceStayedOnTheLine = false;

		for (var width = widthOfFirstLine - 2; width <= widthOfFirstLine + 8; width += 0.25f)
		{
			var lines = Layout(document, width);
			var texts = LineTexts(document, lines);
			spaceStayedOnTheLine |= texts[0] == "PIPE TOP WITH STANCHIONS ";

			Assert.That(document.Size.Width, Is.LessThanOrEqualTo(width + 0.01f), $"Width {width}: {Describe(texts)}");
			foreach (var line in lines)
				Assert.That(line.Bounds.Right, Is.LessThanOrEqualTo(width + 0.01f), $"Width {width}: {Describe(texts)}");
		}

		Assert.That(spaceStayedOnTheLine, Is.True, "Expected a width where the bold word fits and the space after it does not.");
	}

	[Test]
	public void ATabAfterASpaceThatDoesNotFitShouldStayOneCharacter()
	{
		// A run that is only a space, then a run that is only a tab. When the space does not fit
		// there is no room left on the line, and the tab run has no text before the tab to split.
		var runs = new[] { ("PIPE TOP WITH", false), (" ", true), ("\t", false), ("STANCHIONS", true), (" ", false), ("\t", true), ("AND STIFFENING TBC", false) };
		var widthOfFirstWords = NaturalWidth(("PIPE TOP WITH", false));

		foreach (var wrapMode in new[] { WrapMode.Character, WrapMode.Word })
		{
			var document = CreateDocument(wrapMode, runs);
			var text = document.Text;
			var spaceDidNotFit = false;

			for (var width = widthOfFirstWords - 2; width <= widthOfFirstWords + 8; width += 0.25f)
			{
				var lines = Layout(document, width);
				var context = $"{wrapMode}, width {width}: {Describe(LineTexts(document, lines))}";
				spaceDidNotFit |= lines[0].End == "PIPE TOP WITH ".Length || lines[0].End == "PIPE TOP WITH".Length;

				Assert.That(lines[^1].End, Is.EqualTo(text.Length), $"The lines should hold all of the text. {context}");
				foreach (var line in lines)
				{
					foreach (var chunk in line)
					{
						Assert.That(chunk.InlineEnd, Is.LessThanOrEqualTo(chunk.Element.Text.Length), $"A chunk should not be longer than its text. {context}");
						Assert.That(chunk.Text, Is.EqualTo(text.Substring(line.Start + chunk.Start, chunk.Length)), $"A chunk should hold its part of the text. {context}");
					}
				}
			}

			Assert.That(spaceDidNotFit, Is.True, $"{wrapMode}: expected a width where the line ends at the space.");
		}
	}

	[Test]
	public void ATabThatMovesToTheNextLineShouldGoToTheFirstTabStop()
	{
		// When the tab stop after the text is past the right edge, the tab moves to the next line.
		// There it has to reach the first tab stop of that line, not keep the width it had on the line before.
		var widthOfFirstWords = NaturalWidth(("PIPE TOP WITH", false));
		// a tab stop well before the end of the first words, so the next one is well after them
		var tabStop = (float)Math.Ceiling(widthOfFirstWords * 0.8f);
		var sentences = new[]
		{
			new[] { ("PIPE TOP WITH\tSTANCHIONS", false) },
			// the tab as an element of its own
			new[] { ("PIPE TOP WITH", false), ("\t", true), ("STANCHIONS", false) },
		};

		foreach (var runs in sentences)
		{
			foreach (var wrapMode in new[] { WrapMode.Character, WrapMode.Word })
			{
				var document = CreateDocument(wrapMode, runs);
				document.TabStops = TabStopsType.Fixed(tabStop);
				var tabStartedALine = false;

				for (var width = widthOfFirstWords + 1; width <= 3 * tabStop; width += 0.5f)
				{
					var lines = Layout(document, width);
					var context = $"{wrapMode}, {runs.Length} run(s), width {width}, tab stops every {tabStop}: {Describe(LineTexts(document, lines))}";

					for (var i = 0; i < lines.Count; i++)
					{
						var line = lines[i];
						for (var j = 0; j < line.Count; j++)
						{
							var chunk = line[j];
							if (chunk.Text != "\t")
								continue;
							tabStartedALine |= i > 0 && j == 0;

							var stops = chunk.Bounds.Right / tabStop;
							Assert.That(chunk.Bounds.Width, Is.GreaterThan(0), $"A tab should have a width. {context}");
							Assert.That(stops, Is.EqualTo(Math.Round(stops)).Within(0.001), $"A tab should end on a tab stop, this one ends at {chunk.Bounds.Right}. {context}");
							if (j + 1 < line.Count)
								Assert.That(line[j + 1].Bounds.Left, Is.EqualTo(chunk.Bounds.Right).Within(0.01f), $"The text after a tab should start where the tab ends. {context}");
						}
					}
				}

				Assert.That(tabStartedALine, Is.True, $"{wrapMode}, {runs.Length} run(s): expected a width where the tab moves to the next line.");
			}
		}
	}

	[Test]
	public void LinesAndChunksShouldStayConsistentWhenWrapping()
	{
		foreach (var wrapMode in new[] { WrapMode.Character, WrapMode.Word })
		{
			foreach (var runs in Sentences.Concat(LongWords))
			{
				var document = CreateDocument(wrapMode, runs);
				var text = document.Text;

				// a line narrower than the first tab stop cannot hold a tab
				var narrowest = text.Contains('\t') ? 80 : 30;
				foreach (var width in Widths(narrowest, NaturalWidth(runs) + 10))
				{
					var lines = Layout(document, width);
					var context = $"{wrapMode}, width {width}: {Describe(LineTexts(document, lines))}";

					Assert.That(lines[0].Start, Is.EqualTo(0), context);
					Assert.That(lines[^1].End, Is.EqualTo(text.Length), context);

					for (int i = 0; i < lines.Count; i++)
					{
						var line = lines[i];
						if (i > 0)
						{
							Assert.That(line.Start, Is.EqualTo(lines[i - 1].End), $"Line {i} should start where the line before it ends. {context}");
							Assert.That(line.Bounds.Top, Is.EqualTo(lines[i - 1].Bounds.Bottom).Within(0.01f), $"Line {i} should sit below the line before it. {context}");
						}

						Assert.That(line.Count, Is.GreaterThan(0), $"Line {i} should have a chunk. {context}");
						Assert.That(line.Sum(chunk => chunk.Length), Is.EqualTo(line.Length), $"The chunks of line {i} should cover it. {context}");
						Assert.That(line.Sum(chunk => chunk.Bounds.Width), Is.EqualTo(line.Bounds.Width).Within(0.01f), $"The chunks of line {i} should add up to its width. {context}");

						for (int j = 0; j < line.Count; j++)
						{
							var chunk = line[j];
							Assert.That(chunk.Start, Is.EqualTo(j == 0 ? 0 : line[j - 1].End), $"Chunk {j} of line {i} should start where the chunk before it ends. {context}");
							Assert.That(chunk.Bounds.Left, Is.EqualTo(j == 0 ? line.Bounds.Left : line[j - 1].Bounds.Right).Within(0.01f), $"Chunk {j} of line {i} should sit next to the chunk before it. {context}");
							Assert.That(chunk.Text, Is.EqualTo(text.Substring(line.Start + chunk.Start, chunk.Length)), $"Chunk {j} of line {i} should hold its part of the text. {context}");
							AssertChunkIsAsWideAsItsText(chunk, context);
						}
					}
				}
			}
		}
	}
}
