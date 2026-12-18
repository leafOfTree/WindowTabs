namespace Bemo
open Microsoft.FSharp.Reflection

module Serialize =
    let readField (record:obj) fieldName =
        let propInfo = record.GetType().GetProperty(fieldName)
        FSharpValue.GetRecordField(record, propInfo)

    let writeField (record:obj) fieldName fieldValue =
        let t = record.GetType()
        let properties = List2(FSharpType.GetRecordFields(t))
        let values = List2(FSharpValue.GetRecordFields(record)).enumerate.map <| fun (i,value) ->
            let propInfo = properties.at(i)
            if propInfo.Name = fieldName then fieldValue
            else value
        FSharpValue.MakeRecord(t, values.toArray)
