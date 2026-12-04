using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace UsageWidget
{
    // Start suspended so the child cannot launch any descendants before joining our job.
    internal sealed class OwnedProcess : IDisposable
    {
        private SafeFileHandle job;
        internal readonly StreamReader Output;
        internal readonly StreamWriter Input;

        internal OwnedProcess(string exe, string arguments, string directory, string profileVariable = null, string profile = null)
        {
            SafeFileHandle inputRead = null, inputWrite = null, outputRead = null, outputWrite = null;
            var child = new ProcessInfo();
            var environment = IntPtr.Zero;
            job = CreateJobObject(IntPtr.Zero, null);
            try
            {
                if (job.IsInvalid) throw Error("CreateJobObject");
                var limits = new ExtendedLimits();
                limits.Basic.Flags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(limits)))
                    throw Error("SetInformationJobObject");
                var sa = new SecurityAttributes { Size = Marshal.SizeOf(typeof(SecurityAttributes)), Inherit = true };
                if (!CreatePipe(out inputRead, out inputWrite, ref sa, 0) ||
                    !CreatePipe(out outputRead, out outputWrite, ref sa, 0))
                    throw Error("CreatePipe");
                if (!SetHandleInformation(inputWrite, 1, 0) || !SetHandleInformation(outputRead, 1, 0))
                    throw Error("SetHandleInformation");
                var start = new StartupInfo
                {
                    Size = Marshal.SizeOf(typeof(StartupInfo)),
                    Flags = 0x100, // STARTF_USESTDHANDLES
                    Input = inputRead.DangerousGetHandle(),
                    Output = outputWrite.DangerousGetHandle(),
                    Error = outputWrite.DangerousGetHandle()
                };
                var command = new StringBuilder("\"" + exe + "\" " + arguments);
                if (profileVariable != null) environment = ProfileEnvironment(profileVariable, profile);
                if (!CreateProcess(exe, command, IntPtr.Zero, IntPtr.Zero, true,
                    environment == IntPtr.Zero ? 0x08000004u : 0x08000404u, environment, directory, ref start, out child))
                    throw Error("CreateProcess");
                if (!AssignProcessToJobObject(job, child.Process)) throw Error("AssignProcessToJobObject");
                Output = new StreamReader(new FileStream(outputRead, FileAccess.Read), Storage.Utf8);
                outputRead = null;
                Input = new StreamWriter(new FileStream(inputWrite, FileAccess.Write), Storage.Utf8)
                {
                    AutoFlush = true,
                    NewLine = "\n"
                };
                inputWrite = null;
                if (ResumeThread(child.Thread) == uint.MaxValue) throw Error("ResumeThread");
            }
            catch
            {
                if (child.Process != IntPtr.Zero) TerminateProcess(child.Process, 1);
                Dispose();
                throw;
            }
            finally
            {
                if (inputRead != null) inputRead.Dispose();
                if (inputWrite != null) inputWrite.Dispose();
                if (outputRead != null) outputRead.Dispose();
                if (outputWrite != null) outputWrite.Dispose();
                if (child.Process != IntPtr.Zero) CloseHandle(child.Process);
                if (child.Thread != IntPtr.Zero) CloseHandle(child.Thread);
                if (environment != IntPtr.Zero) Marshal.FreeHGlobal(environment);
            }
        }

        private static IntPtr ProfileEnvironment(string variable, string profile)
        {
            var environment = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
                environment[(string)entry.Key] = (string)entry.Value;
            environment[variable] = profile;
            var block = new StringBuilder();
            foreach (var entry in environment) block.Append(entry.Key).Append('=').Append(entry.Value).Append('\0');
            return Marshal.StringToHGlobalUni(block.Append('\0').ToString());
        }

        internal void Stop()
        {
            var handle = Interlocked.Exchange(ref job, null);
            if (handle != null) handle.Dispose();
        }

        public void Dispose()
        {
            Stop();
            if (Output != null) Output.Dispose();
            if (Input == null) return;
            try { Input.Dispose(); }
            catch (IOException) { }
        }

        private static Win32Exception Error(string operation)
        {
            var code = Marshal.GetLastWin32Error();
            return new Win32Exception(code, operation + ": " + new Win32Exception(code).Message);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes
        {
            public int Size;
            public IntPtr SecurityDescriptor;
            [MarshalAs(UnmanagedType.Bool)] public bool Inherit;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr MinimumWorkingSet, MaximumWorkingSet;
            public uint ActiveProcesses;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfo
        {
            public int Size;
            public IntPtr Reserved, Desktop, Title;
            public int X, Y, Width, Height, XChars, YChars, Fill, Flags;
            public short ShowWindow, ReservedSize;
            public IntPtr Reserved2, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            public IntPtr Process, Thread;
            public uint ProcessId, ThreadId;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(SafeFileHandle handle, int type, ref ExtendedLimits info, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, ref SecurityAttributes attributes, uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcess(string app, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes,
            bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo start, out ProcessInfo info);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
