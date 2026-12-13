using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace NianExport
{
    /// <summary>
    /// Late-bound (IDispatch) access to SOLIDWORKS - the same mechanism VBA uses.
    /// No SOLIDWORKS interop DLL is required, so the exe is not tied to one SOLIDWORKS version.
    /// </summary>
    internal static class Com
    {
        private const BindingFlags CallFlags = BindingFlags.InvokeMethod | BindingFlags.GetProperty;

        public static object Call(object target, string name, params object[] args)
        {
            if (target == null) throw new InvalidOperationException("COM call '" + name + "' on a null object.");
            try
            {
                return target.GetType().InvokeMember(name, CallFlags, null, target, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new ComCallException(name, ex.InnerException);
            }
        }

        /// <summary>Calls a method with some ByRef arguments; the args array receives the output values.</summary>
        public static object CallRef(object target, string name, object[] args, params int[] byRefIndexes)
        {
            if (target == null) throw new InvalidOperationException("COM call '" + name + "' on a null object.");
            var modifier = new ParameterModifier(args.Length);
            foreach (int i in byRefIndexes) modifier[i] = true;
            try
            {
                return target.GetType().InvokeMember(name, CallFlags, null, target, args,
                    new[] { modifier }, null, null);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new ComCallException(name, ex.InnerException);
            }
        }

        public static object Get(object target, string name, params object[] args) => Call(target, name, args);

        public static void Set(object target, string name, object value)
        {
            if (target == null) throw new InvalidOperationException("COM set '" + name + "' on a null object.");
            try
            {
                target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, new[] { value });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new ComCallException(name, ex.InnerException);
            }
        }

        public static string Str(object value) => value == null || value is DBNull ? "" : Convert.ToString(value);

        public static int Int(object value)
        {
            if (value == null || value is DBNull) return 0;
            return Convert.ToInt32(value);
        }

        public static bool Bool(object value)
        {
            if (value == null || value is DBNull) return false;
            return Convert.ToBoolean(value);
        }

        public static object[] Array(object value)
        {
            if (value is object[] objects) return objects;
            if (value is System.Array array)
            {
                var result = new object[array.Length];
                int k = 0;
                foreach (object item in array) result[k++] = item;
                return result;
            }
            return System.Array.Empty<object>();
        }

        public static void Release(object comObject)
        {
            try
            {
                if (comObject != null && Marshal.IsComObject(comObject)) Marshal.ReleaseComObject(comObject);
            }
            catch
            {
                // Releasing is best effort only.
            }
        }
    }

    internal sealed class ComCallException : Exception
    {
        public ComCallException(string member, Exception inner)
            : base(member + ": " + inner.Message, inner)
        {
        }
    }

    /// <summary>
    /// Retries calls that SOLIDWORKS rejects while it is busy (RPC_E_CALL_REJECTED / SERVERCALL_RETRYLATER).
    /// Must be registered on the STA worker thread that talks to SOLIDWORKS.
    /// </summary>
    internal sealed class MessageFilter : IOleMessageFilter
    {
        private const int SERVERCALL_ISHANDLED = 0;
        private const int SERVERCALL_RETRYLATER = 2;
        private const int PENDINGMSG_WAITDEFPROCESS = 2;
        private static readonly int RetryLimitMilliseconds = (int)TimeSpan.FromMinutes(30).TotalMilliseconds;

        public static void Register()
        {
            CoRegisterMessageFilter(new MessageFilter(), out _);
        }

        public static void Revoke()
        {
            CoRegisterMessageFilter(null, out _);
        }

        int IOleMessageFilter.HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo)
            => SERVERCALL_ISHANDLED;

        int IOleMessageFilter.RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType)
        {
            if (dwRejectType == SERVERCALL_RETRYLATER && dwTickCount < RetryLimitMilliseconds) return 200;
            return -1;
        }

        int IOleMessageFilter.MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType)
            => PENDINGMSG_WAITDEFPROCESS;

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IOleMessageFilter newFilter, out IOleMessageFilter oldFilter);
    }

    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IOleMessageFilter
    {
        [PreserveSig] int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo);
        [PreserveSig] int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType);
        [PreserveSig] int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType);
    }
}
