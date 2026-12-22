namespace LmdTogether.Multiplayer;

internal sealed class ChatInput
{
    private int _anchor;

    public string Text { get; private set; } = string.Empty;
    public int Cursor { get; private set; }
    public bool HasSelection => _anchor != Cursor;
    public int SelectionStart => Math.Min(_anchor, Cursor);
    public int SelectionEnd => Math.Max(_anchor, Cursor);
    public string Selected => Text[SelectionStart..SelectionEnd];

    public void Clear()
    {
        Text = string.Empty;
        Cursor = 0;
        _anchor = 0;
    }

    public void Type(string typed)
    {
        DeleteSelection();

        foreach (char character in typed)
        {
            if (char.IsControl(character) || Text.Length >= Chat.MaxLength) continue;

            Text = Text.Insert(Cursor, character.ToString());
            Cursor++;
        }

        _anchor = Cursor;
    }

    public void Backspace(bool isWord)
    {
        if (DeleteSelection()) return;

        int from = isWord ? WordLeft(Cursor) : Math.Max(0, Cursor - 1);
        Text = Text.Remove(from, Cursor - from);
        Cursor = from;
        _anchor = Cursor;
    }

    public void Delete(bool isWord)
    {
        if (DeleteSelection()) return;

        int to = isWord ? WordRight(Cursor) : Math.Min(Text.Length, Cursor + 1);
        Text = Text.Remove(Cursor, to - Cursor);
    }

    public void Move(int direction, bool isWord, bool isSelecting)
    {
        int target;
        if (direction < 0) target = isWord ? WordLeft(Cursor) : Math.Max(0, Cursor - 1);
        else target = isWord ? WordRight(Cursor) : Math.Min(Text.Length, Cursor + 1);

        if (!isSelecting && HasSelection) target = direction < 0 ? SelectionStart : SelectionEnd;

        MoveTo(target, isSelecting);
    }

    public void MoveTo(int target, bool isSelecting)
    {
        Cursor = Math.Clamp(target, 0, Text.Length);
        if (!isSelecting) _anchor = Cursor;
    }

    public void SelectAll()
    {
        _anchor = 0;
        Cursor = Text.Length;
    }

    private bool DeleteSelection()
    {
        if (!HasSelection) return false;

        int start = SelectionStart;
        Text = Text.Remove(start, SelectionEnd - start);
        Cursor = start;
        _anchor = start;
        return true;
    }

    private int WordLeft(int from)
    {
        int index = from;
        while (index > 0 && char.IsWhiteSpace(Text[index - 1])) index--;
        while (index > 0 && !char.IsWhiteSpace(Text[index - 1])) index--;
        return index;
    }

    private int WordRight(int from)
    {
        int index = from;
        while (index < Text.Length && !char.IsWhiteSpace(Text[index])) index++;
        while (index < Text.Length && char.IsWhiteSpace(Text[index])) index++;
        return index;
    }
}
