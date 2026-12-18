#include "aqua/buffer.hpp"

#include <cstdio>
#include <cstdlib>
#include <sstream>

namespace aqua {
namespace {

constexpr const char* kBufferFile = "telemetry.log";
constexpr const char* kJournalFile = "commands.log";

std::vector<std::string> splitLines(const std::string& text) {
  std::vector<std::string> lines;
  std::istringstream stream(text);
  std::string line;
  while (std::getline(stream, line)) {
    if (!line.empty()) lines.push_back(line);
  }
  return lines;
}

}  // namespace

void TelemetryBuffer::load() {
  items_.clear();
  auto text = storage_.read(kBufferFile);
  if (!text) return;
  for (const std::string& line : splitLines(*text)) {
    Reading r;
    char id[64];
    long long ms;
    if (std::sscanf(line.c_str(), "%63[^\t]\t%lld\t%lf\t%lf\t%lf\t%lf", id, &ms, &r.levelCm,
                    &r.temperatureC, &r.flowLpm, &r.currentA) != 6) {
      continue;  // пошкоджений рядок пропускається, решта буфера зберігається
    }
    r.messageId = id;
    r.recordedAtMs = ms;
    items_.push_back(r);
  }
  while (items_.size() > capacity_) items_.pop_front();
  dirty_ = false;
}

void TelemetryBuffer::push(const Reading& reading) {
  items_.push_back(reading);
  while (items_.size() > capacity_) {
    items_.pop_front();
    discarded_++;
  }
  dirty_ = true;
}

std::vector<Reading> TelemetryBuffer::peek(size_t count) const {
  std::vector<Reading> result;
  for (size_t i = 0; i < items_.size() && i < count; i++) result.push_back(items_[i]);
  return result;
}

void TelemetryBuffer::drop(size_t count) {
  while (count-- > 0 && !items_.empty()) items_.pop_front();
  dirty_ = true;
}

void TelemetryBuffer::setCapacity(size_t capacity) {
  capacity_ = capacity == 0 ? 1 : capacity;
  while (items_.size() > capacity_) {
    items_.pop_front();
    discarded_++;
    dirty_ = true;
  }
}

void TelemetryBuffer::flush() {
  if (!dirty_) return;
  std::string text;
  char line[200];
  for (const Reading& r : items_) {
    std::snprintf(line, sizeof line, "%s\t%lld\t%.3f\t%.3f\t%.3f\t%.3f\n", r.messageId.c_str(),
                  static_cast<long long>(r.recordedAtMs), r.levelCm, r.temperatureC, r.flowLpm,
                  r.currentA);
    text += line;
  }
  if (storage_.write(kBufferFile, text)) dirty_ = false;
}

void CommandJournal::load() {
  entries_.clear();
  auto text = storage_.read(kJournalFile);
  if (!text) return;
  for (const std::string& line : splitLines(*text)) {
    // id \t виконано(0/1) \t повідомлено(0/1) \t причина
    std::vector<std::string> parts;
    std::string part;
    std::istringstream stream(line);
    while (std::getline(stream, part, '\t')) parts.push_back(part);
    if (parts.size() < 3) continue;
    CommandRecord entry;
    entry.id = parts[0];
    entry.succeeded = parts[1] == "1";
    entry.reported = parts[2] == "1";
    entry.reason = parts.size() > 3 ? parts[3] : "";
    entries_.push_back(entry);
  }
  while (entries_.size() > kCapacity) entries_.pop_front();
}

bool CommandJournal::contains(const std::string& id) const {
  for (const CommandRecord& entry : entries_) {
    if (entry.id == id) return true;
  }
  return false;
}

void CommandJournal::record(const CommandRecord& entry) {
  if (contains(entry.id)) return;
  entries_.push_back(entry);
  while (entries_.size() > kCapacity) entries_.pop_front();
  save();
}

void CommandJournal::markReported(const std::string& id) {
  for (CommandRecord& entry : entries_) {
    if (entry.id == id) entry.reported = true;
  }
  save();
}

std::vector<CommandRecord> CommandJournal::unreported() const {
  std::vector<CommandRecord> result;
  for (const CommandRecord& entry : entries_) {
    if (!entry.reported) result.push_back(entry);
  }
  return result;
}

void CommandJournal::save() {
  std::string text;
  for (const CommandRecord& entry : entries_) {
    std::string reason = entry.reason;
    for (char& c : reason) {
      if (c == '\t' || c == '\n' || c == '\r') c = ' ';
    }
    text += entry.id + "\t" + (entry.succeeded ? "1" : "0") + "\t" +
            (entry.reported ? "1" : "0") + "\t" + reason + "\n";
  }
  storage_.write(kJournalFile, text);
}

}  // namespace aqua
