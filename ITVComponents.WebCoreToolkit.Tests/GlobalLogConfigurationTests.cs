using System.Threading;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    [TestClass]
    public class GlobalLogConfigurationTests
    {
        [TestMethod]
        public void Pausing_The_Log_Only_Silences_The_Flushing_Flow()
        {
            var services = new ServiceCollection();
            services.AddLogging(b => b.UseToolkitLogging());
            using var provider = services.BuildServiceProvider();
            var config = provider.GetRequiredService<IGlobalLogConfiguration>();

            bool otherThread = false;
            using (config.PauseLogging())
            {
                Assert.IsFalse(config.IsEnabled(LogLevel.Warning, "Test"), "the flushing flow itself is silenced");

                // A thread that does not inherit the flushing flow - like any request logging while a flush is running.
                Thread thread;
                using (ExecutionContext.SuppressFlow())
                {
                    thread = new Thread(() => otherThread = config.IsEnabled(LogLevel.Warning, "Test"));
                    thread.Start();
                }

                thread.Join();
            }

            Assert.IsTrue(otherThread, "messages from other threads are not dropped during a flush");
            Assert.IsTrue(config.IsEnabled(LogLevel.Warning, "Test"), "enabled again after the pause");
        }
    }
}
