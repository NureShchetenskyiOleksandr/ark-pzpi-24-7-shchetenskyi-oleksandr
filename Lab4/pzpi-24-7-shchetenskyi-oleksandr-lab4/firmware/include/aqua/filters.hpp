// Фільтри сигналу: медіанний усуває поодинокі викиди, ковзне середнє - шум.
#pragma once

#include <algorithm>
#include <cstddef>
#include <deque>
#include <vector>

namespace aqua {

/// Розмір вікна завжди непарний і не менший за 1.
inline size_t normalizeWindow(int window) {
  size_t size = window < 1 ? 1 : static_cast<size_t>(window);
  return size % 2 == 0 ? size + 1 : size;
}

class MedianFilter {
 public:
  explicit MedianFilter(size_t window = 3) : window_(normalizeWindow(static_cast<int>(window))) {}

  double add(double value) {
    values_.push_back(value);
    while (values_.size() > window_) values_.pop_front();
    std::vector<double> sorted(values_.begin(), values_.end());
    std::sort(sorted.begin(), sorted.end());
    return sorted[sorted.size() / 2];
  }

  void reset() { values_.clear(); }

 private:
  size_t window_;
  std::deque<double> values_;
};

class MovingAverage {
 public:
  explicit MovingAverage(size_t window = 3) : window_(normalizeWindow(static_cast<int>(window))) {}

  double add(double value) {
    values_.push_back(value);
    sum_ += value;
    if (values_.size() > window_) {
      sum_ -= values_.front();
      values_.pop_front();
    }
    return sum_ / static_cast<double>(values_.size());
  }

  void reset() {
    values_.clear();
    sum_ = 0;
  }

 private:
  size_t window_;
  std::deque<double> values_;
  double sum_ = 0;
};

/// Послідовне застосування медіанного фільтра та ковзного середнього до одного каналу.
class SignalPipeline {
 public:
  explicit SignalPipeline(size_t window = 3) : median_(window), average_(window) {}
  double add(double value) { return average_.add(median_.add(value)); }
  void reset() {
    median_.reset();
    average_.reset();
  }

 private:
  MedianFilter median_;
  MovingAverage average_;
};

}  // namespace aqua
