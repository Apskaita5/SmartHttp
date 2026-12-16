using System.Globalization;
using System.Text;

namespace A5Soft.Http.Logging.Dal.Internal
{
    /// <summary>
    /// A minimal JSON writer for the details column, so that the logger needs no JSON package.
    /// The caller is responsible for the structure (commas are inserted automatically).
    /// </summary>
    internal sealed class JsonText
    {
        private readonly StringBuilder _text = new StringBuilder(512);
        private bool _needsComma;


        public JsonText BeginObject() => Open('{');

        public JsonText EndObject() => Close('}');

        public JsonText BeginArray() => Open('[');

        public JsonText EndArray() => Close(']');

        public JsonText Name(string name)
        {
            Comma();
            WriteString(name);
            _text.Append(':');
            _needsComma = false;
            return this;
        }

        public JsonText Value(string value)
        {
            Comma();
            if (null == value) _text.Append("null");
            else WriteString(value);
            _needsComma = true;
            return this;
        }

        public JsonText Value(long? value)
        {
            Comma();
            _text.Append(value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "null");
            _needsComma = true;
            return this;
        }

        public JsonText Value(bool value)
        {
            Comma();
            _text.Append(value ? "true" : "false");
            _needsComma = true;
            return this;
        }

        public JsonText Property(string name, string value) => Name(name).Value(value);

        public JsonText Property(string name, long? value) => Name(name).Value(value);

        public JsonText Property(string name, bool value) => Name(name).Value(value);

        public override string ToString() => _text.ToString();


        private JsonText Open(char bracket)
        {
            Comma();
            _text.Append(bracket);
            _needsComma = false;
            return this;
        }

        private JsonText Close(char bracket)
        {
            _text.Append(bracket);
            _needsComma = true;
            return this;
        }

        private void Comma()
        {
            if (_needsComma) _text.Append(',');
        }

        private void WriteString(string value)
        {
            _text.Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': _text.Append("\\\""); break;
                    case '\\': _text.Append("\\\\"); break;
                    case '\n': _text.Append("\\n"); break;
                    case '\r': _text.Append("\\r"); break;
                    case '\t': _text.Append("\\t"); break;
                    case '\b': _text.Append("\\b"); break;
                    case '\f': _text.Append("\\f"); break;
                    default:
                        if (c < 0x20) _text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else _text.Append(c);
                        break;
                }
            }
            _text.Append('"');
        }
    }
}
