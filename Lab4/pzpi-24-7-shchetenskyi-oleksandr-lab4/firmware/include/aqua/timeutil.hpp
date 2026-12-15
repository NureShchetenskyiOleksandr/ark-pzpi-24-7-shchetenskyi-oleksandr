// Перетворення часу ISO 8601 (UTC) і генерація ідентифікаторів.
#pragma once

#include <cstdint>
#include <optional>
#include <string>

#include "hal.hpp"

namespace aqua {

/// Мілісекунди від 1970 року у вигляд 2026-12-15T16:31:34.123Z.
std::string formatIso8601(int64_t unixMs);

/// Розбирає дату з дробовою частиною секунд і зсувом (Z, +02:00).
std::optional<int64_t> parseIso8601(const std::string& text);

/// Випадковий UUID версії 4.
std::string newUuid(Random& random);

/// Календарний час вважається синхронізованим, якщо він пізніший за 2024 рік.
inline bool clockLooksSynchronized(int64_t unixMs) { return unixMs > 1704067200000LL; }

}  // namespace aqua
