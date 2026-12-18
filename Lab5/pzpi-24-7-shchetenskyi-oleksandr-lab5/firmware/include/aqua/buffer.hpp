// Енергонезалежний кільцевий буфер показів: дані не губляться за відсутності мережі.
#pragma once

#include <deque>
#include <string>
#include <vector>

#include "hal.hpp"

namespace aqua {

struct Reading {
  std::string messageId;
  int64_t recordedAtMs = 0;
  double levelCm = 0;
  double temperatureC = 0;
  double flowLpm = 0;
  double currentA = 0;
};

class TelemetryBuffer {
 public:
  TelemetryBuffer(Storage& storage, size_t capacity)
      : storage_(storage), capacity_(capacity == 0 ? 1 : capacity) {}

  void load();

  /// Додає запис; якщо буфер повний, найстаріший запис відкидається.
  void push(const Reading& reading);

  /// Перші n записів без видалення.
  std::vector<Reading> peek(size_t count) const;

  /// Видаляє n перших записів після підтвердження сервером.
  void drop(size_t count);

  size_t size() const { return items_.size(); }
  size_t discarded() const { return discarded_; }
  void setCapacity(size_t capacity);

  /// Записує буфер у сховище; викликається не частіше, ніж потрібно, щоб зберегти флеш-пам'ять.
  void flush();
  bool dirty() const { return dirty_; }

 private:
  Storage& storage_;
  size_t capacity_;
  std::deque<Reading> items_;
  size_t discarded_ = 0;
  bool dirty_ = false;
};

/// Результат виконання команди, який ще треба повідомити серверу.
struct CommandRecord {
  std::string id;
  bool succeeded = false;
  std::string reason;
  bool reported = false;
};

/// Журнал виконаних команд. Він зберігається у сховищі, тому повторно отримана
/// команда не виконується вдруге, а результат, що не дійшов до сервера,
/// надсилається після відновлення зв'язку або перезапуску.
class CommandJournal {
 public:
  explicit CommandJournal(Storage& storage) : storage_(storage) {}

  void load();
  bool contains(const std::string& id) const;
  void record(const CommandRecord& entry);
  void markReported(const std::string& id);
  std::vector<CommandRecord> unreported() const;

 private:
  static constexpr size_t kCapacity = 32;
  void save();

  Storage& storage_;
  std::deque<CommandRecord> entries_;
};

}  // namespace aqua
