using System.Diagnostics;
using System.Runtime.InteropServices;
using Eto.Forms;
using Eto.Drawing;
using Eto.ExtendedRichTextArea.Model;

namespace Eto.ExtendedRichTextArea;

class MouseBehavior
{
	private readonly TextAreaDrawable _textArea;
	private readonly CaretBehavior _caret;
	private bool _isMouseDown;
	private PointF _mouseDownLocation;
	private PointF _mouseLocation;

	private int _initialIndex;
	private int _lastCaretIndex;
	private bool _isSelectingByWord;
	private bool _isSelectingByParagraph;

	private (string text, int start)? _initialWord;
	private (int start, int end) _initialParagraph;

	// Eto doesn't report the click count, so the clicks that follow a double click are recognized by
	// their time and place.
	private const float MultiClickDistance = 4;
	private readonly Stopwatch _multiClickTimer = new Stopwatch();
	private PointF _multiClickLocation;
	private bool _isDoubleClickMouseDown;

	[DllImport("user32.dll")]
	private static extern uint GetDoubleClickTime();

	private static TimeSpan MultiClickTime => TimeSpan.FromMilliseconds(EtoEnvironment.Platform.IsWindows ? GetDoubleClickTime() : 500);

	public MouseBehavior(TextAreaDrawable textArea, CaretBehavior caret)
	{
		_caret = caret;
		_textArea = textArea;
		_textArea.MouseDown += TextArea_MouseDown;
		_textArea.MouseMove += TextArea_MouseMove;
		_textArea.MouseUp += TextArea_MouseUp;
		_textArea.MouseDoubleClick += TextArea_MouseDoubleClick;
	}

	private void TextArea_MouseDoubleClick(object? sender, MouseEventArgs e)
	{
		if (!_textArea.Enabled)
			return;
		var index = _textArea.Document.GetIndexAt(e.Location);
		if (index >= 0)
		{
			// macOS raises this event again for each click that follows a double click
			if (IsMultiClick(e.Location) && SelectParagraph(index))
			{
				e.Handled = true;
			}
			else
			{
				_multiClickTimer.Restart();
				_multiClickLocation = e.Location;
				var word = _textArea.Document.EnumerateWords(index, true).FirstOrDefault();
				if (word.text != null)
				{
					_initialWord = word;
					_textArea.SetSelection(_textArea.Document.GetRange(word.start, word.start + word.text.Length), true);
					_isSelectingByWord = true;
					e.Handled = true;
				}
			}
		}
		// Eto raises MouseDown for the same click when this event isn't handled
		_isDoubleClickMouseDown = !e.Handled;
	}

	private bool IsMultiClick(PointF location)
	{
		return _multiClickTimer.IsRunning
			&& _multiClickTimer.Elapsed <= MultiClickTime
			&& Math.Abs(location.X - _multiClickLocation.X) <= MultiClickDistance
			&& Math.Abs(location.Y - _multiClickLocation.Y) <= MultiClickDistance;
	}

	private (int start, int end)? GetParagraph(int index)
	{
		var paragraph = _textArea.Document.Enumerate(index, index, false, true).OfType<ParagraphElement>().LastOrDefault();
		if (paragraph == null)
			return null;
		var start = paragraph.DocumentStart;
		return (start, start + paragraph.Length);
	}

	private bool SelectParagraph(int index)
	{
		var paragraph = GetParagraph(index);
		if (paragraph == null)
			return false;
		_initialParagraph = paragraph.Value;
		_textArea.SetSelection(_textArea.Document.GetRange(paragraph.Value.start, paragraph.Value.end), true);
		_isSelectingByParagraph = true;
		_multiClickTimer.Restart();
		return true;
	}

	private void TextArea_MouseUp(object? sender, MouseEventArgs e)
	{
		if (!_textArea.Enabled)
			return;
		if (e.Buttons == MouseButtons.Primary && _initialIndex == _caret.Index && !_isSelectingByWord && !_isSelectingByParagraph)
		{
			_textArea.SetSelection(null, true);
			_textArea.TextArea.SelectionAttributes = _textArea.Document.GetAttributes(_caret.Index, _caret.Index);
		}

		_isMouseDown = false;
		_isSelectingByWord = false;
		_isSelectingByParagraph = false;
	}

	private void TextArea_MouseMove(object? sender, MouseEventArgs e)
	{
		if (!_textArea.Enabled)
			return;
		_mouseLocation = e.Location;
		if (_isMouseDown || _isSelectingByWord || _isSelectingByParagraph)
		{
			var index = _textArea.Document.GetIndexAt(_mouseLocation);
			if (_isSelectingByParagraph)
			{
				// select by paragraph, from the one that was clicked to the one under the mouse
				var paragraph = GetParagraph(index) ?? _initialParagraph;
				var forward = paragraph.start >= _initialParagraph.start;
				var start = forward ? _initialParagraph.start : _initialParagraph.end;
				var end = forward ? paragraph.end : paragraph.start;
				_caret.SetIndex(index, false);
				_textArea.SetSelection(_textArea.Document.GetRange(start, end), true);
				return;
			}
			if (_isSelectingByWord)
			{
				// select by word!
				var forward = index > _initialIndex;
				var word = _textArea.Document.EnumerateWords(index, forward).FirstOrDefault();
				if (word.text != null)
				{
					if (_initialWord != null)
						_initialIndex = forward ? _initialWord.Value.start : _initialWord.Value.start + _initialWord.Value.text.Length;
					index = forward ? word.start + word.text.Length : word.start;
				}
			}
			_caret.SetIndex(index, false);
			_textArea.SetCaretSelection(_initialIndex, true);
		}
	}

	private void TextArea_MouseDown(object? sender, MouseEventArgs e)
	{
		if (!_textArea.Enabled)
			return;
		_isMouseDown = e.Buttons == MouseButtons.Primary;
		_lastCaretIndex = _caret.Index;
		_isSelectingByWord = false;
		_mouseDownLocation = e.Location;
		_mouseLocation = e.Location;
		var index = _textArea.Document.GetIndexAt(_mouseLocation);

		var isDoubleClick = _isDoubleClickMouseDown;
		_isDoubleClickMouseDown = false;
		if (!isDoubleClick)
		{
			// Windows raises this event for each click that follows a double click
			if (_isMouseDown && index >= 0 && IsMultiClick(e.Location) && SelectParagraph(index))
				return;
			_multiClickTimer.Reset();
		}

		if (index >= 0)
		{
			var setSelection = false;
			
			if (e.Buttons == MouseButtons.Alternate 
				&& _textArea.Selection?.Contains(index) != true)
				setSelection = true;
			else if (e.Buttons == MouseButtons.Primary)
				setSelection = true;

			_caret.SetIndex(index, false);
			_initialIndex = index;

			if (setSelection)
			{
				var extendSelection = e.Modifiers == Keys.Shift;
				if (extendSelection)
					_initialIndex = _lastCaretIndex;
				_textArea.SetCaretSelection(_lastCaretIndex, extendSelection);
			}
		}
	}
}
