// SHA-256 за FIPS 180-4 для перевірки цілісності образу прошивки.
#pragma once

#include <cstddef>
#include <cstdint>
#include <string>

namespace aqua {

class Sha256 {
 public:
  Sha256();
  void update(const uint8_t* data, size_t size);
  void update(const std::string& text);
  /// Шістнадцяткове подання геша (нижній регістр); після виклику об'єкт непридатний.
  std::string hexDigest();

 private:
  void processBlock(const uint8_t* block);

  uint32_t state_[8];
  uint8_t buffer_[64];
  size_t bufferSize_ = 0;
  uint64_t totalBytes_ = 0;
};

std::string sha256Hex(const std::string& text);

}  // namespace aqua
