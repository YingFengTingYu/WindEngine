CXX ?= g++
CXXFLAGS ?= -O2 -g -std=c++17 -Wall -Wextra -Wno-missing-field-initializers -Wno-multichar
LDLIBS := -lGL -lbe -lmedia -ltracker
TARGET ?= windengine-haiku

$(TARGET): host.cpp host.h
	$(CXX) $(CPPFLAGS) $(CXXFLAGS) $(LDFLAGS) -o $@ host.cpp $(LDLIBS)
