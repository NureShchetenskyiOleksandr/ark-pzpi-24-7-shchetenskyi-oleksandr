// Мінімальний каркас модульних тестів без зовнішніх залежностей.
#pragma once

#include <functional>
#include <iostream>
#include <sstream>
#include <string>
#include <vector>

namespace test {

struct Case {
  std::string name;
  std::function<void()> body;
};

inline std::vector<Case>& registry() {
  static std::vector<Case> cases;
  return cases;
}

inline int& failures() {
  static int count = 0;
  return count;
}

struct Registrar {
  Registrar(const std::string& name, std::function<void()> body) {
    registry().push_back({name, std::move(body)});
  }
};

template <typename A, typename B>
void checkEqual(const A& actual, const B& expected, const char* left, const char* right,
                const char* file, int line) {
  if (actual == expected) return;
  std::ostringstream out;
  out << file << ":" << line << ": " << left << " == " << right << "\n    очікувано: " << expected
      << "\n    отримано:  " << actual;
  std::cerr << out.str() << "\n";
  failures()++;
}

}  // namespace test

#define TEST(name)                                                  \
  static void test_##name();                                        \
  static test::Registrar registrar_##name(#name, test_##name);      \
  static void test_##name()

#define CHECK(condition)                                                          \
  do {                                                                            \
    if (!(condition)) {                                                           \
      std::cerr << __FILE__ << ":" << __LINE__ << ": CHECK(" #condition ")\n";    \
      test::failures()++;                                                         \
    }                                                                             \
  } while (0)

#define CHECK_EQ(actual, expected) \
  test::checkEqual((actual), (expected), #actual, #expected, __FILE__, __LINE__)
