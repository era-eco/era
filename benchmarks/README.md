# ERA runtime benchmark

`integer_loop.era` runs a 10-million-iteration signed 32-bit integer workload. It executes three untimed warm-up passes, then measures one pass using the Windows high-resolution performance counter. It prints the expected wrapped sum first, followed by elapsed microseconds.

The equivalent Java program is `integer_loop.java`. It performs the same three warm-up passes and measures one pass with `System.nanoTime()`.

## Run

From the ERA project root in PowerShell:

```powershell
.\run.cmd benchmarks\integer_loop.era
```

The ERA program's second numeric line is the internal elapsed microseconds. The runner also prints a separate executable wall-time measurement, which includes Windows process startup and shutdown. Do not use that outer measurement to compare language runtime speed.

For Java, compile and run `integer_loop.java` with a JDK, or paste its contents into an online Java compiler. Compare the second numeric line. Run several times and compare medians; compiler or process startup is outside both timers. An online Java service runs on a different machine, so use it only as a rough reference. A same-machine Java run is required for a controlled comparison. No local JDK was available in the current environment, so ERA has not yet been measured against Java.

## ERA code-generation A/B result

Machine: AMD Ryzen 7 7730U, Windows 11 Home Single Language. The original and optimized emitters were built separately and run in alternating order for eight pairs. Each run used the same source and three untimed warm-up passes. All runs returned `-2014260032` and exited successfully. Values are microseconds.

| Emitter | Eight runs | Median |
| --- | --- | ---: |
| Original generic binary-expression emission | 13,374; 13,644; 14,862; 15,983; 15,252; 14,822; 17,532; 20,442 | 15,057 µs |
| Local-integer fast path | 9,119; 8,799; 10,997; 11,298; 9,949; 13,981; 9,575; 11,523 | 10,473 µs |

The optimized emitter uses a right-hand local integer directly as a machine-code memory operand for addition, subtraction, multiplication, and comparisons. This avoids the generic path's stack push/pop and temporary-register move. The median fell by about 30.4% on this workload. Individual runs varied with machine load and CPU speed, but the optimized build was faster in every alternating pair. This is evidence that the code change improves this ERA workload; it is not evidence that ERA is faster than Java.

An earlier 15–16 ms result used Windows' coarse millisecond tick clock and is discarded. `clock_micros()` uses `QueryPerformanceCounter` and `QueryPerformanceFrequency`. Its public value is a signed 32-bit integer microsecond counter, so elapsed intervals must be shorter than about 35 minutes.

## List-growth trial

`list_growth.era` performs the same ten list appends as the current `examples/integer_list_growth.era` and times the work inside ERA. Five internal readings were 2, 1, 2, 5, and 2 microseconds; the list length was 10 and the last value was 30. A run through `run.cmd` on this machine reported 30.806 ms of executable wall time. The user's separate 1,182–2,749 ms readings were not reproduced here. They include process-launch and shell-host timing and do not match the measured list work. If those long readings persist, compare with `Measure-Command { & .\build\integer_list_growth.exe > $null }` from the project root to isolate the direct process launch.
