// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk excerpt, see sources.json and NOTICE
#pragma once
#include <array>
#include <string>
#include <utility>
namespace util {

  template <class T>
  class FailGuard {
  public:
    FailGuard() = delete;
    FailGuard(T &&f) noexcept:
        _func { std::forward<T>(f) } {}
    FailGuard(FailGuard &&other) noexcept:
        _func { std::move(other._func) } {
      this->failure = other.failure;

      other.failure = false;
    }

    FailGuard(const FailGuard &) = delete;

    FailGuard &
    operator=(const FailGuard &) = delete;
    FailGuard &
    operator=(FailGuard &&other) = delete;

    ~FailGuard() noexcept {
      if (failure) {
        _func();
      }
    }

    void
    disable() { failure = false; }
    bool failure { true };

  private:
    T _func;
  };

  template <class T>
  [[nodiscard]] auto
  fail_guard(T &&f) {
    return FailGuard<T> { std::forward<T>(f) };
  }
}
