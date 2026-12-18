#include "aqua/json.hpp"

#include <cctype>
#include <cmath>
#include <cstdio>
#include <cstdlib>

namespace aqua::json {
namespace {

const Value kNull;

class Parser {
 public:
  explicit Parser(const std::string& source) : s_(source) {}

  std::optional<Value> run() {
    Value value;
    if (!parseValue(value, 0)) return std::nullopt;
    skipSpace();
    if (pos_ != s_.size()) return std::nullopt;
    return value;
  }

 private:
  static constexpr int kMaxDepth = 32;  // захист від переповнення стека

  void skipSpace() {
    while (pos_ < s_.size() && std::isspace(static_cast<unsigned char>(s_[pos_]))) pos_++;
  }

  bool literal(const char* word) {
    size_t length = std::char_traits<char>::length(word);
    if (s_.compare(pos_, length, word) != 0) return false;
    pos_ += length;
    return true;
  }

  bool parseValue(Value& out, int depth) {
    if (depth > kMaxDepth) return false;
    skipSpace();
    if (pos_ >= s_.size()) return false;
    char c = s_[pos_];
    if (c == '{') return parseObject(out, depth);
    if (c == '[') return parseArray(out, depth);
    if (c == '"') {
      out.type = Value::Type::String;
      return parseString(out.text);
    }
    if (c == 't' || c == 'f') {
      out.type = Value::Type::Bool;
      out.boolean = c == 't';
      return literal(out.boolean ? "true" : "false");
    }
    if (c == 'n') return literal("null");
    return parseNumber(out);
  }

  bool parseNumber(Value& out) {
    const char* begin = s_.c_str() + pos_;
    char* end = nullptr;
    double value = std::strtod(begin, &end);
    if (end == begin || !std::isfinite(value)) return false;
    out.type = Value::Type::Number;
    out.number = value;
    pos_ += static_cast<size_t>(end - begin);
    return true;
  }

  static void appendUtf8(std::string& out, unsigned code) {
    if (code < 0x80) {
      out += static_cast<char>(code);
    } else if (code < 0x800) {
      out += static_cast<char>(0xC0 | (code >> 6));
      out += static_cast<char>(0x80 | (code & 0x3F));
    } else {
      out += static_cast<char>(0xE0 | (code >> 12));
      out += static_cast<char>(0x80 | ((code >> 6) & 0x3F));
      out += static_cast<char>(0x80 | (code & 0x3F));
    }
  }

  bool parseString(std::string& out) {
    pos_++;  // початкова лапка
    while (pos_ < s_.size()) {
      char c = s_[pos_++];
      if (c == '"') return true;
      if (c != '\\') {
        out += c;
        continue;
      }
      if (pos_ >= s_.size()) return false;
      char e = s_[pos_++];
      switch (e) {
        case '"': case '\\': case '/': out += e; break;
        case 'b': out += '\b'; break;
        case 'f': out += '\f'; break;
        case 'n': out += '\n'; break;
        case 'r': out += '\r'; break;
        case 't': out += '\t'; break;
        case 'u': {
          if (pos_ + 4 > s_.size()) return false;
          unsigned code = 0;
          for (int i = 0; i < 4; i++) {
            char h = s_[pos_++];
            if (!std::isxdigit(static_cast<unsigned char>(h))) return false;
            code = code * 16 + static_cast<unsigned>(std::isdigit(static_cast<unsigned char>(h)) ? h - '0' : (std::tolower(h) - 'a' + 10));
          }
          appendUtf8(out, code);
          break;
        }
        default: return false;
      }
    }
    return false;
  }

  bool parseArray(Value& out, int depth) {
    out.type = Value::Type::Array;
    pos_++;
    skipSpace();
    if (pos_ < s_.size() && s_[pos_] == ']') {
      pos_++;
      return true;
    }
    while (true) {
      Value item;
      if (!parseValue(item, depth + 1)) return false;
      out.items.push_back(std::move(item));
      skipSpace();
      if (pos_ >= s_.size()) return false;
      char c = s_[pos_++];
      if (c == ']') return true;
      if (c != ',') return false;
    }
  }

  bool parseObject(Value& out, int depth) {
    out.type = Value::Type::Object;
    pos_++;
    skipSpace();
    if (pos_ < s_.size() && s_[pos_] == '}') {
      pos_++;
      return true;
    }
    while (true) {
      skipSpace();
      if (pos_ >= s_.size() || s_[pos_] != '"') return false;
      std::string key;
      if (!parseString(key)) return false;
      skipSpace();
      if (pos_ >= s_.size() || s_[pos_++] != ':') return false;
      Value item;
      if (!parseValue(item, depth + 1)) return false;
      out.keys.push_back(std::move(key));
      out.items.push_back(std::move(item));
      skipSpace();
      if (pos_ >= s_.size()) return false;
      char c = s_[pos_++];
      if (c == '}') return true;
      if (c != ',') return false;
    }
  }

  const std::string& s_;
  size_t pos_ = 0;
};

}  // namespace

const Value& Value::operator[](const std::string& key) const {
  if (type != Type::Object) return kNull;
  for (size_t i = 0; i < keys.size(); i++) {
    if (keys[i] == key) return items[i];
  }
  return kNull;
}

const Value& Value::operator[](size_t index) const {
  return type == Type::Array && index < items.size() ? items[index] : kNull;
}

std::string Value::asString(const std::string& fallback) const {
  return type == Type::String ? text : fallback;
}

double Value::asNumber(double fallback) const {
  return type == Type::Number ? number : fallback;
}

bool Value::asBool(bool fallback) const {
  return type == Type::Bool ? boolean : fallback;
}

std::optional<Value> parse(const std::string& source) {
  return Parser(source).run();
}

std::string quote(const std::string& text) {
  std::string out = "\"";
  for (unsigned char c : text) {
    switch (c) {
      case '"': out += "\\\""; break;
      case '\\': out += "\\\\"; break;
      case '\n': out += "\\n"; break;
      case '\r': out += "\\r"; break;
      case '\t': out += "\\t"; break;
      default:
        if (c < 0x20) {
          char buffer[8];
          std::snprintf(buffer, sizeof buffer, "\\u%04x", c);
          out += buffer;
        } else {
          out += static_cast<char>(c);
        }
    }
  }
  return out + "\"";
}

std::string number(double value, int digits) {
  char buffer[48];
  std::snprintf(buffer, sizeof buffer, "%.*f", digits, value);
  std::string text = buffer;
  if (text.find('.') != std::string::npos) {
    while (text.back() == '0') text.pop_back();
    if (text.back() == '.') text.pop_back();
  }
  return text == "-0" ? "0" : text;
}

}  // namespace aqua::json
