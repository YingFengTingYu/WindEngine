CXX ?= g++
CXXFLAGS ?= -O2 -g -std=c++17 -Wall -Wextra -Wno-missing-field-initializers -Wno-multichar
LDLIBS := -lGL -lbe -lmedia -ltracker -ldevice
TARGET ?= windengine-haiku

$(TARGET): host.cpp host.h mono-host.h joystick.h microphone.cpp microphone.h
	$(CXX) $(CPPFLAGS) $(CXXFLAGS) $(LDFLAGS) -o $@ host.cpp microphone.cpp $(LDLIBS)
