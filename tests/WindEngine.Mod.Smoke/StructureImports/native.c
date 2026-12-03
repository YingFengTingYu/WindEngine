/* Native reference only. The interpreted mod binds the same declarations to the game API. */
#if defined(_MSC_VER)
#define EXPORT __declspec(dllexport)
int _fltused;
#else
#define EXPORT __attribute__((visibility("default")))
#endif

#pragma pack(push, 1)
typedef struct { unsigned char tag; int count; short delta; } Packed;
#pragma pack(pop)
typedef struct { int count; int padding; double total; } Totals;

EXPORT Packed adjust(Packed value, int extra, Totals totals)
{
    value.tag += 1;
    value.count += totals.count + extra;
    value.delta += (short)totals.total;
    return value;
}

EXPORT Totals summarize(Packed first, Packed second)
{
    Totals result = { first.count + second.count, 0, first.delta + second.delta + 0.5 };
    return result;
}

EXPORT int score(int value) { return value + 1; }

EXPORT int alias_slots(int *first, const int *reader, int *last)
{
    if (*reader == 12345678) return *first;
    *first += 2;
    *last = *reader * 3;
    return *first + *reader;
}

EXPORT int mix_slots(Totals *whole, int *count, const Totals *reader, Totals *destination)
{
    whole->count += 7;
    *count += 2;
    destination->count = reader->count * 2;
    destination->total = reader->total + 0.5;
    return whole->count + reader->count;
}

EXPORT int overlap_slots(int *word, unsigned char *middle)
{
    *word += 257;
    *middle ^= 90;
    return *word;
}

EXPORT void write_failure(int *first, int *second)
{
    *first += 13;
    *second = *first * 3;
}

EXPORT void numeric_slots(signed char *a, short *b, unsigned short *c, unsigned int *d,
                          long long *e, unsigned long long *f, float *g, double *h)
{
    *a += 1;
    *b += 2;
    *c += 3;
    *d += 4;
    *e -= 5;
    *f += 6;
    *g += 0.5f;
    *h -= 0.25;
}
