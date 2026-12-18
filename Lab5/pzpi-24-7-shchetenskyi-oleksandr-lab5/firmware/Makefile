# Збирання: make sim (симулятор), make test (модульні тести), make all
CXX      ?= g++
CXXFLAGS ?= -std=c++17 -O2 -Wall -Wextra -Wpedantic -Werror -Iinclude
BUILD    := build

CORE := $(wildcard src/*.cpp)
CORE_OBJ := $(patsubst src/%.cpp,$(BUILD)/core/%.o,$(CORE))
SIM := $(wildcard platform/sim/*.cpp)
SIM_OBJ := $(patsubst platform/sim/%.cpp,$(BUILD)/sim/%.o,$(SIM))
TEST := $(wildcard tests/*.cpp)
TEST_OBJ := $(patsubst tests/%.cpp,$(BUILD)/tests/%.o,$(TEST))

all: $(BUILD)/aqua_sim $(BUILD)/aqua_tests

sim: $(BUILD)/aqua_sim

test: $(BUILD)/aqua_tests
	$(BUILD)/aqua_tests

$(BUILD)/aqua_sim: $(CORE_OBJ) $(SIM_OBJ)
	$(CXX) $^ -o $@ -pthread

$(BUILD)/aqua_tests: $(CORE_OBJ) $(TEST_OBJ)
	$(CXX) $^ -o $@

$(BUILD)/core/%.o: src/%.cpp $(wildcard include/aqua/*.hpp)
	@mkdir -p $(dir $@)
	$(CXX) $(CXXFLAGS) -c $< -o $@

$(BUILD)/sim/%.o: platform/sim/%.cpp $(wildcard include/aqua/*.hpp) $(wildcard platform/sim/*.hpp)
	@mkdir -p $(dir $@)
	$(CXX) $(CXXFLAGS) -Iplatform/sim -c $< -o $@

$(BUILD)/tests/%.o: tests/%.cpp $(wildcard include/aqua/*.hpp) $(wildcard tests/*.hpp)
	@mkdir -p $(dir $@)
	$(CXX) $(CXXFLAGS) -Itests -c $< -o $@

clean:
	rm -rf $(BUILD)

.PHONY: all sim test clean
