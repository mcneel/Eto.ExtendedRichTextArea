using Eto.Drawing;
using Eto.Forms;

namespace Eto.ExtendedRichTextArea.Model;

public class ParagraphElement : ContainerElement<IInlineElement>
{
	List<Line>? _lines;
	WrapMode? _wrapMode;

	public WrapMode? WrapMode
	{
		get => _wrapMode;
		set
		{
			_wrapMode = value;
			this.GetDocument()?.MeasureIfNeeded();
		}
	}

	TextAlignment? _textAlignment;
	public TextAlignment? TextAlignment
	{
		get => _textAlignment;
		set
		{
			_textAlignment = value;
			this.GetDocument()?.MeasureIfNeeded();
		}
	}

	protected override ContainerElement<IInlineElement> Clone()
	{
		var clone = (ParagraphElement)base.Clone();
		clone._wrapMode = _wrapMode;
		clone._textAlignment = _textAlignment;
		return clone;
	}


	protected override ContainerElement<IInlineElement> Create() => new ParagraphElement
	{
		WrapMode = WrapMode,
		TextAlignment = TextAlignment
	};
	
	protected override IInlineElement CreateElement() => new TextElement();

	public override PointF? GetPointAt(int start, out Line? line)
	{
		if (_lines == null)
		{
			line = null;
			return null;
		}
		start += DocumentStart;
		for (int i = 0; i < _lines.Count; i++)
		{
			Line? currentLine = _lines[i];
			if (currentLine.Start > start)
				break;
			if (currentLine.End < start)
				continue;
			var lineStart = start - currentLine.Start;

			for (int j = 0; j < currentLine.Count; j++)
			{
				Chunk? chunk = currentLine[j];
				if (chunk.Start <= lineStart && chunk.End >= lineStart)
				{
					line = currentLine;
					return chunk.GetPointAt(lineStart - chunk.Start);
				}
			}
			line = currentLine;
			return currentLine.Bounds.Location;
		}
		line = null;
		return Bounds.Location;
	}

	public static (int index, float width) FindSplitIndex(int length, float maxWidth, Func<int, float> measure)
	{
		int lo = 0;
		int hi = length; // inclusive upper bound via "lo < hi" pattern
		float width = 0;
		float goodWidth = 0;

		while (lo < hi)
		{
			int mid = (lo + hi + 1) / 2; // bias upward to avoid infinite loop
			width = measure(mid);

			if (width <= maxWidth)
			{
				lo = mid;
				goodWidth = width;
			}
			else
				hi = mid - 1;
		}

		return (Math.Max(lo, 1), goodWidth);
	}

	public static int BackUpToWordBoundary(string text, int idx)
	{
		if (idx <= 0) return 0;
		if (idx >= text.Length) return text.Length;

		// If we're in the middle of a word, back up to whitespace.
		int i = idx;
		while (i > 0 && !char.IsWhiteSpace(text[i - 1]))
			i--;

		// If we backed up to 0 (single huge word), just split at idx.
		return i == 0 ? idx : i;
	}

	/// <summary>
	/// Finds the last place to wrap in part of a text, which is just after its last whitespace character.
	/// </summary>
	/// <returns>The index to wrap at, after <paramref name="start"/>, or -1 when that part has no whitespace.</returns>
	static int FindLastWrapIndex(string text, int start, int end)
	{
		for (int i = Math.Min(end, text.Length); i > start; i--)
		{
			if (char.IsWhiteSpace(text[i - 1]))
				return i;
		}
		return -1;
	}

	/// <summary>
	/// A place on the line being measured where a word can wrap, with the state of the line just before
	/// the chunk that holds it, so the line can be taken back to that chunk and wrapped there.
	/// </summary>
	struct WrapPoint
	{
		public int ElementIndex;
		public int InlineIndex;
		public int ChunkInlineStart;
		public int ChunkCount;
		public int ChunkStart;
		public int LineStart;
		public PointF ChunkLocation;
		public SizeF Size;
		public float Baseline;
	}

	static readonly char[] SpecialChars = new[] { SpecialCharacters.SoftBreakCharacter, SpecialCharacters.TabCharacter };
	protected override SizeF MeasureOverride(Attributes defaultAttributes, SizeF availableSize, PointF location)
	{
		_lines ??= new List<Line>();
		_lines.Clear();

		// availableSize += (SizeF)location;
		SizeF size = SizeF.Empty;
		SizeF totalSize = SizeF.Empty;
		int chunkStart = 0;
		var separatorLength = SeparatorLength;
		int lineStart = DocumentStart;
		PointF chunkLocation = location;
		var line = new Line { Start = lineStart };
		var paragraphAttributes = defaultAttributes.Merge(Attributes, false);
		var document = this.GetDocument();
		var wrapMode = WrapMode ?? document?.WrapMode ?? Forms.WrapMode.Word;
		var textAlignment = TextAlignment ?? document?.TextAlignment ?? Forms.TextAlignment.Left;
		// the last place on the current line where a word can wrap, when wrapping by word
		WrapPoint? wrapPoint = null;
		// set when the line is taken back to a wrap point: where to continue in the element, and where to wrap
		int resumeAt = -1;
		int wrapAt = -1;
		for (int i = 0; i < Count; i++)
		{
			var inlineStart = 0;
			if (resumeAt >= 0)
			{
				// continuing inside this element, lineStart is already there
				inlineStart = resumeAt;
				resumeAt = -1;
			}
			else if (i > 0)
				lineStart += separatorLength;
			var element = this[i];
			// element.Start = start; // shouldn't be needed anymore, but maybe do this in release mode to self-heal?

			do
			{
				var idx = element.Text?.IndexOfAny(SpecialChars, inlineStart) ?? 0;

				bool hasSoftBreak = false;
				bool hasTabStop = false;
				var elementLength = (idx >= 0 ? idx : element.Length) - inlineStart;
				if (idx >= 0 && element.Text![idx] == SpecialCharacters.TabCharacter)
				{
					hasTabStop = true;
				}
				else if (idx >= 0 && element.Text![idx] == SpecialCharacters.SoftBreakCharacter)
				{
					// soft line break
					hasSoftBreak = true;
				}

				// wrapping at a wrap point: only the text before it stays on this line
				var wrapHere = wrapAt >= 0;
				if (wrapHere)
				{
					elementLength = wrapAt - inlineStart;
					wrapAt = -1;
				}

				var available = availableSize - new SizeF(chunkLocation.X, 0);
				var elementSize = element.Measure(paragraphAttributes, available, inlineStart, elementLength, out var baseline);

				void NextLine()
				{
					line.End = lineStart;
					line.Bounds = new RectangleF(location, size);
					_lines.Add(line);
					totalSize.Height += size.Height;
					totalSize.Width = Math.Max(totalSize.Width, size.Width);

					line = new Line { Start = lineStart };
					location.Y += size.Height;
					chunkLocation = location;
					size = SizeF.Empty;
					chunkStart = 0;
					wrapPoint = null;
				}

				WrapPoint CurrentWrapPoint(int inlineIndex, int chunkInlineStart) => new WrapPoint
				{
					ElementIndex = i,
					InlineIndex = inlineIndex,
					ChunkInlineStart = chunkInlineStart,
					ChunkCount = line.Count,
					ChunkStart = chunkStart,
					LineStart = lineStart,
					ChunkLocation = chunkLocation,
					Size = size,
					Baseline = line.Baseline
				};

				void AddChunk(Chunk chunk)
				{
					if (chunk.Length <= 0)
						return;
					if (wrapMode == Forms.WrapMode.Word && element.Text?.Length > 0)
					{
						// remember the last place in this chunk where the line can wrap
						var wrapIndex = FindLastWrapIndex(element.Text, chunk.InlineStart, chunk.InlineEnd);
						if (wrapIndex >= 0)
							wrapPoint = CurrentWrapPoint(wrapIndex, chunk.InlineStart);
					}
					line.Add(chunk);
					line.Baseline = Math.Max(line.Baseline, baseline);

					size.Height = Math.Max(size.Height, chunk.Bounds.Height);
					size.Width += chunk.Bounds.Width;
					chunkLocation.X += chunk.Bounds.Width;

					lineStart += chunk.Length;
					chunkStart += chunk.Length;
					inlineStart += chunk.Length;
				}

				if (wrapHere)
				{
					// this text was on the line before, only a space at its end can be wider than the room left
					elementSize.Width = Math.Min(elementSize.Width, Math.Max(available.Width, 0));
					var chunk = new Chunk(element, chunkStart, elementLength, new RectangleF(chunkLocation, elementSize), inlineStart);
					AddChunk(chunk);
					NextLine();
					continue;
				}

				if (wrapMode != Forms.WrapMode.None && elementLength > 0 && elementSize.Width > available.Width)
				{
					// split into multiple chunks if it's too wide
					var split = FindSplitIndex(
						elementLength,
						available.Width - 2,
						idx => element.Measure(paragraphAttributes, available, inlineStart, idx, out baseline).Width);

					if (wrapMode == Forms.WrapMode.Word && element.Text?.Length > 0)
					{
						var wrapIndex = FindLastWrapIndex(element.Text, inlineStart, inlineStart + split.index);
						if (wrapIndex >= 0)
						{
							// split after the last whitespace that fits and re-measure new width
							split.index = wrapIndex - inlineStart;
							split.width = element.Measure(paragraphAttributes, available, inlineStart, split.index, out baseline).Width;
						}
						else if (wrapPoint is WrapPoint wp)
						{
							// The word that does not fit started earlier on the line, in another element or
							// after a tab. Take the line back to the chunk that holds the last wrap point and
							// measure again from there, wrapping at that point this time.
							while (line.Count > wp.ChunkCount)
								line.RemoveAt(line.Count - 1);
							line.Baseline = wp.Baseline;
							size = wp.Size;
							chunkLocation = wp.ChunkLocation;
							chunkStart = wp.ChunkStart;
							lineStart = wp.LineStart;
							wrapPoint = null;
							wrapAt = wp.InlineIndex;
							resumeAt = wp.ChunkInlineStart;
							i = wp.ElementIndex - 1;
							break;
						}
						// otherwise the word is wider than the line, so it is split where it stops fitting
					}

					// FindSplitIndex gives one character even when it does not fit. That is only needed
					// on an empty line, otherwise the character goes on the next line.
					if (split.width <= 0 && chunkStart > 0)
						split.index = 0;

					// A space that does not fit stays at the end of the line. It must not make the line
					// wider than the available width, or the document gets wider than its view.
					split.width = Math.Min(split.width, Math.Max(available.Width, 0));

					if (split.index > 0)
					{
						elementSize.Width = split.width;
						var chunk = new Chunk(element, chunkStart, split.index, new RectangleF(chunkLocation, elementSize), inlineStart);
						AddChunk(chunk);
					}

					// new line for the rest of the text in the next iteration
					if (split.index < elementLength)
					{
						NextLine();
						// the tab or soft break after this text is handled once all of the text is placed
						continue;
					}
				}
				else
				{
					var chunk = new Chunk(element, chunkStart, elementLength, new RectangleF(chunkLocation, elementSize), inlineStart);
					AddChunk(chunk);
				}

				if (hasTabStop)
				{
					var indent = GetNextTabStop(chunkLocation.X) - chunkLocation.X;

					elementSize.Width = indent;
					if (chunkLocation.X + elementSize.Width > availableSize.Width)
					{
						// tab stop goes beyond the available width, so move to the next line
						NextLine();
						// the tab now goes to the first tab stop of that line
						indent = GetNextTabStop(chunkLocation.X) - chunkLocation.X;
						elementSize.Width = indent;
					}
					
					// add a chunk for the tab stop so it renders
					var chunk = new Chunk(element, chunkStart, 1, new RectangleF(chunkLocation, elementSize), inlineStart);
					line.Add(chunk);

					chunkStart++;
					lineStart++;
					inlineStart++;
					chunkLocation.X += indent;
					size.Width += indent;

					// a word after the tab can wrap to the next line
					if (wrapMode == Forms.WrapMode.Word)
						wrapPoint = CurrentWrapPoint(inlineStart, inlineStart);
				}
				if (hasSoftBreak)
				{
					NextLine();
					inlineStart++;
					line.Start++;
					lineStart++;
				}

			} while (inlineStart < element.Length);
		}
		line.End = lineStart;
		if (size.Height <= 0)
			size.Height = paragraphAttributes.LineHeight ?? Document.GetDefaultFont().LineHeight;
		// if (size.Width == 0)
		// 	size.Width = 1;
		line.Bounds = new RectangleF(location, size);
		_lines.Add(line);

		totalSize.Height += size.Height;
		totalSize.Width = Math.Max(totalSize.Width, size.Width);

		return totalSize;
	}

	private float GetNextTabStop(float x)
	{
		var doc = this.GetDocument();
		if (doc != null)
			return doc.GetNextTabStop(x);
		return x + FixedTabStops.DefaultTabStop - (int)x % FixedTabStops.DefaultTabStop;

	}

	public override int GetIndexAt(PointF point)
	{
		if (_lines == null)
			return -1;
		for (int i = 0; i < _lines.Count; i++)
		{
			Line? line = _lines[i];
			if (line == null)
				continue;
			if (line.Bounds.Bottom < point.Y)
				continue;
			var index = line.GetIndexAt(point);
			if (index >= 0)
				return index + line.Start - DocumentStart;
		}
		return -1;
	}

	public override bool InsertAt(int start, IElement element)
	{
		if (element is TextElement insertSpan && Parent?.Separator != null)
		{
			var text = insertSpan.Text;
			var lines = text.Split(new[] { Parent.Separator }, StringSplitOptions.None);
			if (lines.Length == 0)
				return false;
			if (lines.Length > 1)
			{
				var insertParagraph = this;

				for (int i = 0; i < lines.Length; i++)
				{
					if (i > 0)
					{
						if (start > 0)
						{
							// next line splits or adds a new paragraph
							var right = ((IBlockElement)insertParagraph).Split(start) ?? insertParagraph.Create();  //Parent.CreateElement();
							if (right != null && right is ParagraphElement rightParagraph)
							{
								// Parent.Adjust(Parent.IndexOf(this), -right.Length);
								// if we split, we need to insert right paragraph after the current paragraph
								Parent.Insert(Parent.IndexOf(insertParagraph) + 1, right);
								insertParagraph = rightParagraph;
								start = 0;
							}
						}
						else
						{
							// inserting at start, so just add a new paragraph before
							var newParagraph = (ParagraphElement)insertParagraph.Create(); //Parent.CreateElement();
							newParagraph.Attributes = Attributes?.Clone();
							var insertIndex = Parent.IndexOf(insertParagraph);
							// When continuation insertion lands on an empty paragraph created by a prior split
							// (e.g. text contains "\n\n"), inserting before reorders the blank line to the end.
							// Insert after that empty paragraph to preserve source line order.
							if (insertParagraph.Length == 0)
								Parent.Insert(insertIndex + 1, newParagraph);
							else
								Parent.Insert(insertIndex, newParagraph);
							insertParagraph = newParagraph;
							start = 0;
						}
					}

					var lineText = lines[i];
					var span = insertSpan.WithText(lineText);
					if (!insertParagraph.InsertInParagraph(start, span))
						return false;
					start += span.Length;

				}
				return true;
			}
			else
			{
				insertSpan.Start = start;
			}
		}

		return InsertInParagraph(start, element);
	}

	private bool InsertInParagraph(int start, IElement element)
	{
		if (element is not IInlineElement inline)
			return false;

		var (child, index, position) = FindAt(start);

		inline.Start = start;
		if (index >= 0 && child != null)
		{
			if (child.Merge(start - child.Start, inline))
			{
				return true;
			}
			else
			{
				var rightSpan = child.Split(start - child.Start);
				if (rightSpan is IInlineElement rightElement)
				{
					Insert(index + 1, rightElement);
				}
			}
		}

		return base.InsertAt(start, element);
	}

	public override void Paint(Graphics graphics, RectangleF clipBounds)
	{
		if (_lines == null)
			return;
		for (int i = 0; i < _lines.Count; i++)
		{
			Line? line = _lines[i];
			if (!line.Bounds.Intersects(clipBounds))
				continue;
			line.Paint(graphics, clipBounds);
		}
	}

	public override IEnumerable<Chunk> EnumerateChunks(int start, int end)
	{
		if (_lines == null)
			yield break;

		for (int i = 0; i < _lines.Count; i++)
		{
			var line = _lines[i];
			if (line.Start >= end)
				break;
			if (line.End <= start)
				continue;
			var chunkStart = start - line.Start;
			var chunkEnd = end - line.Start;
			for (int j = 0; j < line.Count; j++)
			{
				Chunk? chunk = line[j];
				if (chunk.Start >= chunkEnd)
					break;
				if (chunk.End <= chunkStart)
					continue;
				yield return chunk;
			}
		}
	}

	public override IEnumerable<Line> EnumerateLines(int start, bool forward = true)
	{
		if (_lines == null)
			yield break;
		var lines = forward ? _lines : _lines.Reverse<Line>();
		foreach (var line in lines)
		{
			if (forward && line.End < start)
				continue;
			else if (!forward && line.Start > start)
				continue;

			yield return line;
		}
	}

	public override bool IsValid()
	{
		if (!base.IsValid())
			return false;

		/*
		if (_lines == null || _lines.Count == 0)
			return true;

		var idx = 0;
		for (int i = 0; i < _lines.Count; i++)
		{
			Line? line = _lines[i];
			if (line == null || line.Count == 0)
				continue;
			if (line.Start < 0 || line.End < line.Start || line.Bounds.IsEmpty)
				return false;
			for (int j = 0; j < line.Count; j++)
			{

			}
			if (line.Start != idx)
				return false;
			idx = line.End;
		}*/

		return true;
	}

	protected override void RemoveItem(int index)
	{
		var item = this[index];
		base.RemoveItem(index);
		if (Count == 0)
		{
			Attributes = Attributes?.Merge(item.Attributes, true) ?? item.Attributes?.Clone();
		}
	}

	protected override void ClearItems()
	{
		if (Count == 1)
		{
			Attributes = Attributes?.Merge(this[0].Attributes, true) ?? this[0].Attributes?.Clone();
		}
		base.ClearItems();
	}

	protected override void InsertItem(int index, IInlineElement item)
	{
		base.InsertItem(index, item);
		if (Count == 1 && Attributes == null)
		{
			Attributes = item.Attributes?.Clone();
		}
	}

	protected override float AlignOverride(SizeF totalSize)
	{
		var alignment = TextAlignment ?? this.GetDocument()?.TextAlignment ?? Forms.TextAlignment.Left;
		float? minOffsetX = null;
		for (int i = 0; i < _lines?.Count; i++)
		{
			var line = _lines[i];
			if (line == null)
				continue;
			float offsetX = 0;
			if (alignment == Forms.TextAlignment.Center)
				offsetX = (totalSize.Width - line.Bounds.Width) / 2;
			else if (alignment == Forms.TextAlignment.Right)
				offsetX = totalSize.Width - line.Bounds.Width;
			minOffsetX = minOffsetX != null ? Math.Min(minOffsetX.Value, offsetX) : offsetX;

			line.Bounds = new RectangleF(line.Bounds.Location + new SizeF(offsetX, 0), line.Bounds.Size);
			for (int j = 0; j < line.Count; j++)
			{
				var chunk = line[j];
				chunk.Bounds = new RectangleF(chunk.Bounds.Location + new SizeF(offsetX, 0), chunk.Bounds.Size);
			}
		}
		return minOffsetX ?? 0;
	}
}
