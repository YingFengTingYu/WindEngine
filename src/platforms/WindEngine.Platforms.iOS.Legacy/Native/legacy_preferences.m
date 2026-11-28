#import <Foundation/Foundation.h>
#include <stdlib.h>
#include <string.h>

char *WindLegacy_PreferencesCopyString(const char *name)
{
    @autoreleasepool
    {
        id value = [[NSUserDefaults standardUserDefaults] objectForKey:[NSString stringWithUTF8String:name]];
        return [value isKindOfClass:[NSString class]] ? strdup([value UTF8String]) : NULL;
    }
}

void WindLegacy_PreferencesFreeString(char *value)
{
    free(value);
}

void WindLegacy_PreferencesSetString(const char *name, const char *value)
{
    @autoreleasepool
    {
        [[NSUserDefaults standardUserDefaults] setObject:[NSString stringWithUTF8String:value]
                                                  forKey:[NSString stringWithUTF8String:name]];
    }
}

int WindLegacy_PreferencesGetBool(const char *name, int *value)
{
    @autoreleasepool
    {
        NSUserDefaults *preferences = [NSUserDefaults standardUserDefaults];
        NSString *key = [NSString stringWithUTF8String:name];
        if ([preferences objectForKey:key] == nil)
        {
            return 0;
        }
        *value = [preferences boolForKey:key] ? 1 : 0;
        return 1;
    }
}

int WindLegacy_PreferencesGetInt(const char *name, int *value)
{
    @autoreleasepool
    {
        NSUserDefaults *preferences = [NSUserDefaults standardUserDefaults];
        NSString *key = [NSString stringWithUTF8String:name];
        if ([preferences objectForKey:key] == nil)
        {
            return 0;
        }
        *value = (int)[preferences integerForKey:key];
        return 1;
    }
}

int WindLegacy_PreferencesGetDouble(const char *name, double *value)
{
    @autoreleasepool
    {
        NSUserDefaults *preferences = [NSUserDefaults standardUserDefaults];
        NSString *key = [NSString stringWithUTF8String:name];
        if ([preferences objectForKey:key] == nil)
        {
            return 0;
        }
        *value = [preferences doubleForKey:key];
        return 1;
    }
}

void WindLegacy_PreferencesSetBool(const char *name, int value)
{
    @autoreleasepool
    {
        [[NSUserDefaults standardUserDefaults] setBool:value != 0 forKey:[NSString stringWithUTF8String:name]];
    }
}

void WindLegacy_PreferencesSetInt(const char *name, int value)
{
    @autoreleasepool
    {
        [[NSUserDefaults standardUserDefaults] setInteger:value forKey:[NSString stringWithUTF8String:name]];
    }
}

void WindLegacy_PreferencesSetDouble(const char *name, double value)
{
    @autoreleasepool
    {
        [[NSUserDefaults standardUserDefaults] setDouble:value forKey:[NSString stringWithUTF8String:name]];
    }
}
