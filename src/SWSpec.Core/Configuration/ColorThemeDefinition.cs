using System;
using System.Collections.Generic;

namespace SWSpec.Core.Configuration;

/// <summary>
/// Описание цветовой темы оформления интерфейса (встроенной или пользовательской из JSON).
/// </summary>
public sealed class ColorThemeDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDark { get; set; } = true;
    public Dictionary<string, string> Colors { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
