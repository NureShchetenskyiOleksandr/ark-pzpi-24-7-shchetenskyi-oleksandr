#include <iostream>

#include "test.hpp"

int main() {
  int passed = 0;
  for (const auto& test : test::registry()) {
    int before = test::failures();
    test.body();
    bool ok = test::failures() == before;
    std::cout << (ok ? "[ OK ] " : "[FAIL] ") << test.name << "\n";
    if (ok) passed++;
  }
  std::cout << "\nТестів: " << test::registry().size() << ", успішно: " << passed
            << ", невдало: " << test::registry().size() - passed << "\n";
  return test::failures() == 0 ? 0 : 1;
}
