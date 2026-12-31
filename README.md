# ELEVED LATENCY

Lightweight DPC and ISR latency test for Windows. It shows which drivers take CPU time, and for how long.

## Screenshot

![ELEVED LATENCY](images/image.png)

## How to use

- Download `ElevedLatency.exe` from Releases and run it from any folder: it is a single file and nothing has to be installed.
- Windows 10 (1903 or later) or 11, 64-bit: it uses the .NET Framework 4.8 included in Windows. Administrator rights are needed because Windows gives kernel events only to administrators.
- Choose the delay and the test length, then press **Start**. For a clean result leave mouse and keyboard still until the test ends.
- When the test ends you see the total latency, in milliseconds and nanoseconds: the time of all DPCs and ISRs added up. It grows with the length of the test, so compare tests of the same length.
- Wake-up latency and hard page faults are measured too, and shown on their own.

## Saved tests

- Every test is saved in `Documents\ELEVED LATENCY`.
- Click a test in the side menu to see it again. Tick two or more to compare them: each value shows how much it went down or up from the test before.
- **Delete** moves the selected tests to the Recycle Bin.

## Build

`BUILD.bat` builds `dist\ElevedLatency.exe` from the source (needs the .NET 10 SDK).


