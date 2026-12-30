/* Split from OpenCorePkg SSDT-SBUS-MCHC.dsl */
DefinitionBlock ("", "SSDT", 2, "ACDT", "SBUS    ", 0x00000001)
{
    External (_SB_.PCI0.SBUS, DeviceObj)
    Device (_SB.PCI0.SBUS.BUS0)
    {
        Name (_CID, "smbus")
        Name (_ADR, Zero)
        Method (_STA, 0, NotSerialized)
        {
            If (_OSI ("Darwin")) { Return (0x0F) }
            Else { Return (Zero) }
        }
    }
}
