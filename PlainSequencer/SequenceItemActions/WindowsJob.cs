using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>
    /// Has Windows end a step's program, and all that it started, if PlainSequencer ends first, whatever ended it. Otherwise one left by Task Manager would be in a hidden console, where nobody could see it.
    /// Linux has nothing like this that works from outside of the program
    /// </summary>
    internal sealed class WindowsJob : IDisposable
    {
        private const int ExtendedLimitInformation = 9;
        private const uint KillOnJobClose = 0x2000;

        private IntPtr job;

        private WindowsJob(IntPtr job) => this.job = job;

        /// <returns>Null if it isn't Windows, or it wouldn't let the program have one. It's only for when something goes wrong, so the step can do without</returns>
        public static WindowsJob TryMake(Process process)
        {
            if (!OperatingSystem.IsWindows())
                return null;

            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
                return null;

            var retval = new WindowsJob(job);
            try
            {
                if (retval.SetLimits(KillOnJobClose) && AssignProcessToJobObject(job, process.Handle))
                    return retval;
            }
            catch (Exception)
            {
                // It has already finished
            }

            retval.Dispose();
            return null;
        }

        /// <summary>The program finished by itself, so anything it left running is meant to be, such as a server</summary>
        public void LetGo() => SetLimits(0);

        private bool SetLimits(uint flags)
        {
            var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = flags } };
            return SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>());
        }

        /// <summary>Ends whatever is still running, unless it has been let go</summary>
        public void Dispose()
        {
            if (job != IntPtr.Zero)
                CloseHandle(job);
            job = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int informationClass, ref ExtendedLimits information, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
