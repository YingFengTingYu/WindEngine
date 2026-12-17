CXX ?= g++
CXXFLAGS ?= -O2 -g -std=c++17 -Wall -Wextra -Wno-missing-field-initializers -Wno-multichar
LDLIBS := -lGL -lbe -lmedia -ltracker -ldevice
TARGET ?= windengine-haiku

$(TARGET): host.cpp host.h mono-host.h joystick.h microphone.cpp microphone.h
	$(CXX) $(CPPFLAGS) $(CXXFLAGS) $(LDFLAGS) -o $@ host.cpp microphone.cpp $(LDLIBS)

# Cross-builds can transfer the launcher and run this step on a native Haiku host.
.PHONY: metadata
metadata: $(TARGET)
	$(CXX) $(CPPFLAGS) $(CXXFLAGS) $(LDFLAGS) -o "$(TARGET).metadata" metadata.cpp -lbe
	"$(abspath $(TARGET)).metadata" "$(TARGET)" "$(dir $(TARGET))haiku"
	$(RM) "$(TARGET).metadata"
