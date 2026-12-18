// Мінімальний розбирач і засоби запису JSON, достатні для обміну із сервером.
#pragma once

#include <optional>
#include <string>
#include <vector>

namespace aqua::json {

class Value {
 public:
  enum class Type { Null, Bool, Number, String, Array, Object };

  Type type = Type::Null;
  bool boolean = false;
  double number = 0;
  std::string text;
  std::vector<Value> items;        // елементи масиву або значення полів об'єкта
  std::vector<std::string> keys;   // імена полів об'єкта

  bool isNull() const { return type == Type::Null; }
  bool isObject() const { return type == Type::Object; }
  bool isArray() const { return type == Type::Array; }

  /// Поле об'єкта; для відсутнього поля повертає Null.
  const Value& operator[](const std::string& key) const;
  const Value& operator[](size_t index) const;
  size_t size() const { return items.size(); }

  std::string asString(const std::string& fallback = "") const;
  double asNumber(double fallback = 0) const;
  bool asBool(bool fallback = false) const;
  bool isNumber() const { return type == Type::Number; }
  bool isString() const { return type == Type::String; }
};

/// Повертає порожнє значення, якщо текст не є коректним JSON.
std::optional<Value> parse(const std::string& source);

/// Текст у лапках із екрануванням.
std::string quote(const std::string& text);

/// Число без зайвих нулів (для запису у JSON).
std::string number(double value, int digits = 3);

}  // namespace aqua::json
