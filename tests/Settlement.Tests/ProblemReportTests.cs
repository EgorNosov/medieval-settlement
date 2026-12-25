using Settlement.Presentation.Interface;

namespace Settlement.Tests;

public class ProblemReportTests
{
    private static readonly ProblemReport Report = new()
    {
        Version = "0.1.0", System = "Windows 10.0.26100", Video = "Radeon RX 580", Driver = "vulkan", Window = "1600×900", Quality = "Висока",
    };

    [Fact]
    public void Tells_the_game_the_computer_and_the_map()
    {
        var text = (Report with { Game = new(777, "рік 1, день 5", 12, false, "Суворо") }).Text();
        Assert.Equal("""
            Гра: Сполох 0.1.0
            Система: Windows 10.0.26100
            Відеокарта: Radeon RX 580
            Графіка: vulkan, якість «Висока», вікно 1600×900
            Поселення: карта 777, рік 1, день 5, мешканців 12, складність «Суворо»

            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void After_a_crash_the_newest_save_is_told()
    {
        Assert.Contains("Останнє збереження: карта 9, рік 2, день 1, мешканців 30\n", (Report with { Game = new(9, "рік 2, день 1", 30, false, Saved: true) }).Text());
        Assert.Contains("мешканців 30, творчість\n", (Report with { Game = new(9, "рік 2, день 1", 30, true, Saved: true) }).Text());
        Assert.Contains("Поселення: немає\n", Report.Text());
    }
}
