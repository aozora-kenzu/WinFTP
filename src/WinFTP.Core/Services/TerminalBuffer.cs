using System.Text;

namespace WinFTP.Services;

// Buffer terminal VT100/ANSI ringan untuk merender output interaktif SSH (backspace, clear, CR, cursor move, erase line)
public sealed class TerminalBuffer
{
    private const int MaxLines = 2000;
    private readonly List<StringBuilder> _lines = [new StringBuilder()];
    private int _row;
    private int _col;

    // State parser escape sequence antar chunk
    private enum ParseState { Normal, Escape, Csi, Osc, OscEscape }
    private ParseState _state = ParseState.Normal;
    private readonly StringBuilder _csiParams = new();

    public void Clear()
    {
        _lines.Clear();
        _lines.Add(new StringBuilder());
        _row = 0;
        _col = 0;
        _state = ParseState.Normal;
        _csiParams.Clear();
    }

    public void Append(string chunk)
    {
        if (string.IsNullOrEmpty(chunk))
            return;

        for (var i = 0; i < chunk.Length; i++)
        {
            var ch = chunk[i];
            switch (_state)
            {
                case ParseState.Normal:
                    ProcessNormalChar(ch);
                    break;

                case ParseState.Escape:
                    if (ch == '[')
                    {
                        _csiParams.Clear();
                        _state = ParseState.Csi;
                    }
                    else if (ch == ']')
                    {
                        _state = ParseState.Osc;
                    }
                    else if (ch == 'c')
                    {
                        // RIS (Reset terminal / clear screen)
                        Clear();
                    }
                    else if (ch is '(' or ')' or '*' or '+')
                    {
                        // Charset designation — abaikan 1 karakter berikutnya jika ada
                        if (i + 1 < chunk.Length) i++;
                        _state = ParseState.Normal;
                    }
                    else
                    {
                        _state = ParseState.Normal;
                    }
                    break;

                case ParseState.Csi:
                    if (ch is >= '@' and <= '~')
                    {
                        HandleCsiCommand(_csiParams.ToString(), ch);
                        _csiParams.Clear();
                        _state = ParseState.Normal;
                    }
                    else
                    {
                        _csiParams.Append(ch);
                    }
                    break;

                case ParseState.Osc:
                    if (ch == '\x07')
                    {
                        _state = ParseState.Normal;
                    }
                    else if (ch == '\x1B')
                    {
                        _state = ParseState.OscEscape;
                    }
                    break;

                case ParseState.OscEscape:
                    _state = ch == '\\' ? ParseState.Normal : ParseState.Osc;
                    break;
            }
        }
    }

    private void ProcessNormalChar(char ch)
    {
        switch (ch)
        {
            case '\x1B':
                _state = ParseState.Escape;
                break;

            case '\r':
                _col = 0;
                break;

            case '\n':
                _row++;
                while (_row >= _lines.Count)
                    _lines.Add(new StringBuilder());
                TrimScrollback();
                break;

            case '\b':
                if (_col > 0)
                    _col--;
                break;

            case '\t':
                var spaces = 4 - (_col % 4);
                for (var s = 0; s < spaces; s++)
                    WritePrintable(' ');
                break;

            case '\x07': // BEL
            case '\0':
                break;

            default:
                if (!char.IsControl(ch))
                    WritePrintable(ch);
                break;
        }
    }

    private void WritePrintable(char ch)
    {
        var line = _lines[_row];
        while (line.Length < _col)
            line.Append(' ');

        if (_col < line.Length)
            line[_col] = ch;
        else
            line.Append(ch);

        _col++;
    }

    private void HandleCsiCommand(string paramText, char command)
    {
        // Abaikan private mode prefix seperti ?2004h / ?1h
        if (paramText.StartsWith('?') || paramText.StartsWith('>'))
            return;

        var parts = string.IsNullOrEmpty(paramText)
            ? []
            : paramText.Split(';');

        int GetParam(int idx, int defaultValue)
            => idx < parts.Length && int.TryParse(parts[idx], out var v) && v > 0 ? v : defaultValue;

        int GetRawParam(int idx, int defaultValue)
            => idx < parts.Length && int.TryParse(parts[idx], out var v) ? v : defaultValue;

        var line = _lines[_row];
        switch (command)
        {
            case 'J': // Erase in Display (clear screen)
                var modeJ = GetRawParam(0, 0);
                if (modeJ is 2 or 3)
                {
                    _lines.Clear();
                    _lines.Add(new StringBuilder());
                    _row = 0;
                    _col = 0;
                }
                else if (modeJ == 0)
                {
                    if (_col < line.Length)
                        line.Length = _col;
                    if (_row + 1 < _lines.Count)
                        _lines.RemoveRange(_row + 1, _lines.Count - _row - 1);
                }
                break;

            case 'K': // Erase in Line
                var modeK = GetRawParam(0, 0);
                if (modeK == 0)
                {
                    if (_col < line.Length)
                        line.Length = _col;
                }
                else if (modeK == 1)
                {
                    var end = Math.Min(_col + 1, line.Length);
                    for (var i = 0; i < end; i++)
                        line[i] = ' ';
                }
                else if (modeK == 2)
                {
                    line.Clear();
                    _col = 0;
                }
                break;

            case 'D': // Cursor Backward
                _col = Math.Max(0, _col - GetParam(0, 1));
                break;

            case 'C': // Cursor Forward
                _col += GetParam(0, 1);
                break;

            case 'G': // Cursor Horizontal Absolute (1-based)
                _col = Math.Max(0, GetParam(0, 1) - 1);
                break;

            case 'P': // Delete Character(s)
                var delCount = GetParam(0, 1);
                if (_col < line.Length)
                {
                    var actual = Math.Min(delCount, line.Length - _col);
                    line.Remove(_col, actual);
                }
                break;

            case '@': // Insert Blank Character(s)
                var insCount = GetParam(0, 1);
                while (line.Length < _col)
                    line.Append(' ');
                line.Insert(_col, new string(' ', insCount));
                break;

            case 'H': // Cursor Position (home -> sering dipasangkan dengan 2J saat clear)
            case 'f':
                if (string.IsNullOrEmpty(paramText))
                {
                    _col = 0;
                }
                break;
        }
    }

    private void TrimScrollback()
    {
        if (_lines.Count > MaxLines)
        {
            var excess = _lines.Count - MaxLines;
            _lines.RemoveRange(0, excess);
            _row = Math.Max(0, _row - excess);
        }
    }

    public string GetText()
    {
        var sb = new StringBuilder(_lines.Count * 48);
        for (var i = 0; i < _lines.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(_lines[i]);
        }
        return sb.ToString();
    }

    public int GetCaretIndex()
    {
        var idx = 0;
        for (var i = 0; i < _row && i < _lines.Count; i++)
            idx += _lines[i].Length + 1;
        return idx + Math.Min(_col, _lines[_row].Length);
    }
}
