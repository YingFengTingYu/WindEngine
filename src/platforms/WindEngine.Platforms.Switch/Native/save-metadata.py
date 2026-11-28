"""Set account save fields in the Switch application control property emitted by nacptool."""
import struct
import sys
from pathlib import Path

path = Path(sys.argv[1])
data = bytearray(path.read_bytes())
sizes = [int(value, 0) for value in sys.argv[2:]]
if len(data) != 0x4000 or len(sizes) != 2 or any(n <= 0 or n >= 2**63 or n % 0x4000 for n in sizes):
    sys.exit("Expected a NACP and positive save and journal sizes aligned to 16 KiB")
# NacpStruct.startup_user_account, user_account_save_data_size and its journal.
data[0x3025] = 1
struct.pack_into("<QQ", data, 0x3080, *sizes)
path.write_bytes(data)
