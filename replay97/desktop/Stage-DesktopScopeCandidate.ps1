[CmdletBinding()]
param([switch]$Commit)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$candidate=Join-Path $mod 'build/desktop-scope-v42'
$control='C:\HeroDual\Control'
$dllNames=@('HerosAdventureCoop.Diagnostics.dll','HerosAdventureCoop.BattlePilot.dll','HerosAdventureCoop.GameUi.dll')
$new=[ordered]@{
    'HerosAdventureCoop.Diagnostics.dll'='287BAC35D2B12F525290E9CDD47A4FE6C5EF55C692C03312DEDDE2BED122591B'
    'HerosAdventureCoop.BattlePilot.dll'='DD82A55E49A28FD64357DF7FF79A07E37B1F76C237CF55B3277AECF2EDFAF86D'
    'HerosAdventureCoop.GameUi.dll'='BD8F50E015602DD10A0656E54783DF2580CC30C80855E1132631D4ED8B88F10C'
}
$baselines=@(
    [ordered]@{
        Label='v5'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='AF3F3E13A39127B43C76ABE80A38B096EBFCFABCA386AC33D260E1298F020526'
            'HerosAdventureCoop.BattlePilot.dll'='F3CBAE5A90F640DD91A61A19647CA1F4515CD9AD5B86C31AB616AF8D6084929C'
            'HerosAdventureCoop.GameUi.dll'='AE18DDFB6B4514C53B24898F4E05FA3E4C94BD06DBECCAC4E15537706023C9DF'
        }
        Views='DB1D443AD59F27683F2BD187ACCA867376A33376A3D5390FE445706065E7904B'
    },
    [ordered]@{
        Label='v7'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='5EE7D6A1BB2E66EE1FF40AE8D83AF5CA03579F9EE9DB00B40253A5FF7971A536'
            'HerosAdventureCoop.BattlePilot.dll'='D9CF2781184627264E89D0DE94D7793A7501987EFF18B22AC401BC2C8C1AF505'
            'HerosAdventureCoop.GameUi.dll'='2926009672343B0A60C8D35C7A524C05915752775D68460C76C28D4EE80422B3'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v8'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='5EE7D6A1BB2E66EE1FF40AE8D83AF5CA03579F9EE9DB00B40253A5FF7971A536'
            'HerosAdventureCoop.BattlePilot.dll'='36D455CE3329D81ADF2F7E4AE752F4B06FB3E25C3B73A20BDED5D12527FCB24A'
            'HerosAdventureCoop.GameUi.dll'='DC2C8F1CAD15936CEA0DB702ECD4442BD8D3562C5D4FCD10E6FC29B70FDF9273'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v9'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='353A387843E5F63CE7D36CDA860087EE69BAC22305E3B2FB440B3D999E3BA3A1'
            'HerosAdventureCoop.BattlePilot.dll'='5AA6ECCEC9C6C8CCBB2B3F437F745D0972F6998083174D21A4D39DB90D2C299C'
            'HerosAdventureCoop.GameUi.dll'='0548C362BD5DA2BB46274DBA2187C899D6663ED1FA7FAE40DE57779CB1613227'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v10'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='0C0E74E5A7EE4A7AB0DF3FF25F63C2752452D2870BD85E6C5AB2C2CF65EA83E4'
            'HerosAdventureCoop.BattlePilot.dll'='80B4C5A06A6C15795F93D87CB8895074BEA531A2EBEE45B8F9B8D5856289C8BF'
            'HerosAdventureCoop.GameUi.dll'='5F1C4D9F72BFE8F8450AA2B681C4C4E76C752B8BE7A74ACB8ADADAE08D54A397'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v11'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='1BE1EB7AEF0CA918985CBA87F904C64B6EFE50E82DE459E20C59DF4F1BF38137'
            'HerosAdventureCoop.BattlePilot.dll'='02B758688FB617E594DA23678840C96F2146615D1B8DF5928219BC98B260BC37'
            'HerosAdventureCoop.GameUi.dll'='344FF04896BE72737F54413E1263BFCD0B182853C0422FCFD29F53EA8CB10750'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v12'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='332A991C4AC00BD61FB5B8852A633040BF4F8F560A50C44C95A9C686BFE2FA3E'
            'HerosAdventureCoop.BattlePilot.dll'='4AD1D3960D9EBA6C35DA7C54CBF7EDD843F2058259343047EF131CA9FD011E6C'
            'HerosAdventureCoop.GameUi.dll'='9BD5091EA03AAA123F913FDD87E342425EC5FC5B7640236ED9CE1D8A7B1217B7'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v13'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='332A991C4AC00BD61FB5B8852A633040BF4F8F560A50C44C95A9C686BFE2FA3E'
            'HerosAdventureCoop.BattlePilot.dll'='7782E94564738765BF53137085C65885DE288E68C85495A9066CD4E2A2422937'
            'HerosAdventureCoop.GameUi.dll'='8132767021B45A19897BB845EEE07DB02E2827B39E51CD15DCEFDE7FFA107406'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v14'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='EEE4789E3785BA470947432DF6F278C53CE40AF37C8F777649BB1B4619887278'
            'HerosAdventureCoop.BattlePilot.dll'='46AEB457C60B74692E14C497505637E5C50F63EC0E10ACE1A3C19B3C41267FDB'
            'HerosAdventureCoop.GameUi.dll'='BBC714CB5E1C9938F33DD1EDCC7BA3A0C5FA6E493C2555AFDF98E4C12EF9A1A4'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v15'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='EEE4789E3785BA470947432DF6F278C53CE40AF37C8F777649BB1B4619887278'
            'HerosAdventureCoop.BattlePilot.dll'='F80E76133CB3DF7367DC7CA541CED370CB5428B415E8DDD4DA2A9FFB439C4A1D'
            'HerosAdventureCoop.GameUi.dll'='AA244BC5ACC78BF266C0416CD987A1C7A129912933B294A6B10F74D7A5BC5B7C'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v16'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='33BC1EC5037C031CBE4ED74DBC64B88B3137930ED6E46090A7EB780B1D3795FB'
            'HerosAdventureCoop.BattlePilot.dll'='52EDE5F8125F458E128D13B7EA2668E805D3355B9C443DF3DC882ED64B819E39'
            'HerosAdventureCoop.GameUi.dll'='F35FAD5A0801DDB632CE173407F9CDD97D9E74B9FEE20968F491AC4013DED224'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v17'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='33BC1EC5037C031CBE4ED74DBC64B88B3137930ED6E46090A7EB780B1D3795FB'
            'HerosAdventureCoop.BattlePilot.dll'='73E25AF536E012DB5B10636E13FD41A373AAEDE77208D34EBF3E8FAABA9E7E60'
            'HerosAdventureCoop.GameUi.dll'='5997F76FDBF7B08400236C20AF472D28B0C0E4152F93D2BEFFBC7C8436BBD758'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v18'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='33BC1EC5037C031CBE4ED74DBC64B88B3137930ED6E46090A7EB780B1D3795FB'
            'HerosAdventureCoop.BattlePilot.dll'='A5CBE3ED3C2BAFC4E5A461131A7BFB2614DA40A1537D89CBB858A06090E586C6'
            'HerosAdventureCoop.GameUi.dll'='8859A55B08DBA553C9275F6E7FDEF082D5458BC7EE5B9FFAC12FA0A35DD8331B'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v19'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='334E5432F96EE4B024A188B11FDA24F8D1AA6535F9222C69AE5D7FA1855A2238'
            'HerosAdventureCoop.BattlePilot.dll'='A4A34FDFDAF1F5FDA60453A9D9D0A7F16C83A8F836B02580AF0DB6E5176FE1B4'
            'HerosAdventureCoop.GameUi.dll'='6950F0F25E41C77A2088EB3C53D6B074E33A94874F04B8BD3E149F3F2604E3E6'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v20'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='1A9E1A32DDD75571196B2B1338531CCDE34D6347E204F71C6D8C3BC819E25FA4'
            'HerosAdventureCoop.BattlePilot.dll'='0E2AB6FC14A3C5F95301BBE69BCAA3A3AE96593402918CD99674261429195030'
            'HerosAdventureCoop.GameUi.dll'='E22601378D8D69112A3D7D2905B4E5A291A48EB8FC298471DC340B68A21E8E95'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v21'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='53C60FC156B0F62B0576F4AB9126B4E5129F32388660B9D507EBC729CEAAD024'
            'HerosAdventureCoop.BattlePilot.dll'='E2E09E2E242B4435B7DAC883511B26DD8DF034DE56BF195C1E0A0032A6C15455'
            'HerosAdventureCoop.GameUi.dll'='04161CA930C0083E8317F720817BD3895FC904D524DEAD5F761C9C6FB313314B'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v22'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='B212ACF1D3E7C7C47751751BB0FA691D21C46F0BD74A63B69BB71F0158DE0B12'
            'HerosAdventureCoop.BattlePilot.dll'='B4563E02DDA71AE230B7D596BC1CE477691880770767F400CAB0A7A9B2D68286'
            'HerosAdventureCoop.GameUi.dll'='BC9D6B42CE63804323BF18736C966C5568C5A40CE68A39CFA58C505E7B90BAE5'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v23'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='8C4DD599FD4B2C0A2F7C7B1E569107F42A47635BD4A0762BC99D47EDF0F91462'
            'HerosAdventureCoop.BattlePilot.dll'='FCA111A862157EB397E587B91F69EB040D3219BBD408E9CFA36CEB75C1836A58'
            'HerosAdventureCoop.GameUi.dll'='C41C56557BC99FF33B813D40FC71B27326E87045AC3971B92F10505464C2885F'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v24'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='DA4C0C77CCFC0D5C84A05030C04E4ABBB665B3D59A5576A91D83DC2D3E06166D'
            'HerosAdventureCoop.BattlePilot.dll'='AF1D7A34016E6784EFB007EFDCDF4A3F4F49F4F43972D1D3F2DADFC14F5BE925'
            'HerosAdventureCoop.GameUi.dll'='F798E3050FB01738CE55B13EBF92A6743BC1FBDE44E836F3067CC92D5D264C42'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v25'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='CA643B9CCB4522C78F0958357315FF02CEAD97E7F4D3953A633647B281460134'
            'HerosAdventureCoop.BattlePilot.dll'='9F6B4FD62D4FE517105FB8DD8CB6472444AFE64898740B9410919EC4949238C2'
            'HerosAdventureCoop.GameUi.dll'='3564553C245BE8203B9A3DA8A454AA7EC27B2E85003978A15E3B754D396ADE54'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v26'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='E9789BDA500F86BA7A05829609C48CD45648CAD947144A45ED023E7155D2DCC7'
            'HerosAdventureCoop.BattlePilot.dll'='BDBB21D1A0260E3EBA4A22E19BDC45606CD4EE1C30B5E1914A0A2B4DA3FB0F01'
            'HerosAdventureCoop.GameUi.dll'='EE02746FADB92395243F6D1E375CFAF32D5549A172DD359B7F948A7B6E9F0F96'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v27'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='07386EF418F02DAB66AAE7B6B4E4C038DEA4AC4AC6ECB3F246DC664E032B62CA'
            'HerosAdventureCoop.BattlePilot.dll'='33E3967BA4CB293C389CAE6C2747B40590BE08A3C1534858E8ABFCC25FAE0289'
            'HerosAdventureCoop.GameUi.dll'='A92FF9F52717D0D375047DB7FA283CD02FBFB4AF3BD72F22CC94A69493BC72D7'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v28'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='8EDC9EF3B645E1D63566DEF7CBC8FA89DFBD0DEB3CC20D454B58DE9DC4BFAECE'
            'HerosAdventureCoop.BattlePilot.dll'='0ACAF042E7B29FFF291881E6267D9623E2CB1996F9721DF626BFA9F94265A6BE'
            'HerosAdventureCoop.GameUi.dll'='FDACCB6AF360B1649B29D8ACAE77BCBE48908E18511B430816B552E4D815B0C7'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v29'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='E8F9FD4BDBE3E4234CD98E2F81C82DE9D9753B4478D57BFF4E7E43B6462CB272'
            'HerosAdventureCoop.BattlePilot.dll'='C4AA0F413EB20171669D515BB0F3D9A86791330826994975BE2D8D3317E4E8D0'
            'HerosAdventureCoop.GameUi.dll'='3081F5E6A742153D269B7D79834DC62ACDE249058F02778F46327D12E19EAD21'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v30'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='57ABDAF092464EF983815BE69C3DBCDCEF9CFE677329A4572FBE4DC4D6B7DB2E'
            'HerosAdventureCoop.BattlePilot.dll'='0652300C6C05B3ABC985E8AF34142AFFB1C4B56B1CBB13C5EF34EED482022751'
            'HerosAdventureCoop.GameUi.dll'='4F1EE8DC13127621B9FF76C1FA6DDE889010359D39399918875076E6CC968DB2'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v31'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='540527E7838E30CD5313F4C3A65085DF95F114DDF35665011C08C231F01CB730'
            'HerosAdventureCoop.BattlePilot.dll'='8F683D1F7275B7AC00422E611BD8710A3D0F691F8F5EDF93A0E8D9CB641EC79D'
            'HerosAdventureCoop.GameUi.dll'='791D70335EC7EABFDFCF5C39AA8EB7270E2189E02C598ED6E76D1EE44EF93153'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v32'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='85F626C41458F255D5BC15BA9CA216A94362B4C9771B78B60F58531971E4E080'
            'HerosAdventureCoop.BattlePilot.dll'='F07FDF09E4752DC9B1DC3F225B2ED33DBB5765EF91498A0F7ED6435E2BBBC446'
            'HerosAdventureCoop.GameUi.dll'='E41BA5FAA392BF57673BA81D5154589978D7F19F3F97539B6D6566751083043F'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v33'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='85F626C41458F255D5BC15BA9CA216A94362B4C9771B78B60F58531971E4E080'
            'HerosAdventureCoop.BattlePilot.dll'='FF0C5D7D77340B5C32380AC61AFA0C681A4372F718FBDF050536A15ABB2EA54C'
            'HerosAdventureCoop.GameUi.dll'='8501443CD54446E1D35C6BFA0D7C4C518AEEEB22CD497D2090CB9829E0D066DF'
        }
        Views='E4EBAC9EA948666298FA499F743EDF0E874A32A4495709498570F8488AE616C5'
    },
    [ordered]@{
        Label='v34'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='30CB195FDAAAE27BF1C437C0C1670E14CA64FDFEB8F5DDBD681B987B1BC5A43F'
            'HerosAdventureCoop.BattlePilot.dll'='74C88161D0ACD484CD344188FDBEAF6CE1F5A7A52873C3931D375132CBF5B052'
            'HerosAdventureCoop.GameUi.dll'='FBBCCF68B885AC28682759E957A08CDAB2383B7443D83A07E7CD8202AEA5427D'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    },
    [ordered]@{
        Label='v35'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='F7BCF31D654EAF6EB7C0B857DBFF37FC9110467DC60E70A74C4D63A170CB5A8D'
            'HerosAdventureCoop.BattlePilot.dll'='ACD27A52CB7827F20B05FB2C83A2099210C187E4ED9C54CE620A90A669486474'
            'HerosAdventureCoop.GameUi.dll'='56EAF1E4ADB95ACB61E45A0328F7C7B110337E8060008C9DEFB71E0A5945F862'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    },
    [ordered]@{
        Label='v36'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='FFB89F9F49D40BA30B7FAE3B90F3831CE86BD9EE5FC8146A5A42D5B3B1CFB2C1'
            'HerosAdventureCoop.BattlePilot.dll'='B7BC5D2976B98640065887B1E2975BB02AFC6255DE427CE608FACED72B2E3656'
            'HerosAdventureCoop.GameUi.dll'='EABB675E7825B416B2D159506373AA1090D2E5AAAC5C06BD9E8D79BF07E32E1C'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    },
    [ordered]@{
        Label='v37'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='84A5E0A259E53B531B203BC503BCFA447537897F86193C888F9B52A24B5A4510'
            'HerosAdventureCoop.BattlePilot.dll'='582CD40850EBCF0D37BDAFEB9403C6023E667B1E6974BCFA35903BF689B6701F'
            'HerosAdventureCoop.GameUi.dll'='98ABF54EA1579906CB6082A8B43C33B7398D29A4C752B1A3EF57A4922C0082ED'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    },
    [ordered]@{
        Label='v38'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='F6AC2E2C8C29513E98C4B6D14C14EF07C05709FAE11E3C79CE5F793D5D6E9DD0'
            'HerosAdventureCoop.BattlePilot.dll'='BC128CF5539FE2321918834A98D9E6EC0ABDDC65EF09DEAA0596910CAF156D95'
            'HerosAdventureCoop.GameUi.dll'='CF391BEE8C59B220F94754DA1A41C6C0C98FF903042704C2C3C422C51465E403'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    },
    [ordered]@{
        Label='v39'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='3CDBDF547D7D689E06615BE99CE89E666F9AA0062E596A44722DA806ADC40F65'
            'HerosAdventureCoop.BattlePilot.dll'='04EB82AFD76804BEB387A111A12F01CD00EBBBA97A86A6711540A333F59BF714'
            'HerosAdventureCoop.GameUi.dll'='2EA311D4F70EE603D82754729B265488C77FE7A73CDDE3EF9D42D4265D439829'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    },
    [ordered]@{
        Label='v40'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='73A72463878102FBE987258F00EB510F5B7C840F86CAF2D2AA3CF6835F58C4C6'
            'HerosAdventureCoop.BattlePilot.dll'='8EF7EFBC3D732118EA18ED9B3928D264B2B3D9C4788127CDDBD8832E9B93C18C'
            'HerosAdventureCoop.GameUi.dll'='C8E019051684C304AB496920F9757179A3133EE592AC880621B31D2AFBA67416'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    },
    [ordered]@{
        Label='v41'
        Dlls=[ordered]@{
            'HerosAdventureCoop.Diagnostics.dll'='80520D15F611A7AD212BF2653A55D1094091CA0C9408429CC96AABDE3A9F69D0'
            'HerosAdventureCoop.BattlePilot.dll'='4E48D4158BB0CFC4000C580EB0C91C90A0F34485EBFF882DD735BC3F90D016D4'
            'HerosAdventureCoop.GameUi.dll'='6F9CE373A9ABE8D08F86D0897EB0C77455B0A3F6E530758951FB340AA8F6F9CA'
        }
        Views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
    }
)
$views='F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994'
function Hash([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash}
function Replace-PreservingDacl([string]$Source,[string]$Destination,[string]$Backup){
    if([IO.File]::Exists($Backup)){throw "Replacement backup already exists: $Backup"}
    $temp="$Destination.codex-$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::Copy($Source,$temp,$false)
        [IO.File]::Replace($temp,$Destination,$Backup)
    } finally {
        if([IO.File]::Exists($temp)){[IO.File]::Delete($temp)}
    }
}
function Set-ManifestHashes($record){
    $record.Plugin=$new['HerosAdventureCoop.Diagnostics.dll']
    $record.Diagnostics=$new['HerosAdventureCoop.Diagnostics.dll']
    $record.BattlePilot=$new['HerosAdventureCoop.BattlePilot.dll']
    $record.GameUi=$new['HerosAdventureCoop.GameUi.dll']
    $record.Views=$views
    foreach($name in $new.Keys){$record.CandidateHashes | Add-Member -NotePropertyName $name -NotePropertyValue $new[$name] -Force}
}

if(-not (Test-Path -LiteralPath $candidate -PathType Container)){throw "Candidate folder missing: $candidate"}
$src=@{}
foreach($name in $dllNames){
    $file=Join-Path (Join-Path $candidate (($name -replace '^HerosAdventureCoop\.(.*)\.dll$','$1').ToLowerInvariant())) $name
    if($name -eq 'HerosAdventureCoop.Diagnostics.dll'){$file=Join-Path "$candidate/diagnostics" $name}
    if($name -eq 'HerosAdventureCoop.BattlePilot.dll'){$file=Join-Path "$candidate/battlepilot" $name}
    if($name -eq 'HerosAdventureCoop.GameUi.dll'){$file=Join-Path "$candidate/gameui" $name}
    if((Hash $file) -cne $new[$name]){throw "Candidate hash mismatch: $file"}
    $src[$name]=$file
}
$viewsFile=Join-Path "$candidate/gameui" 'HerosAdventureCoop.Views.dll'
if((Hash $viewsFile) -cne $views){throw 'Candidate Views hash mismatch'}
$manifest=Join-Path $control 'deployment.json'
$record=Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json
$manifestAlreadyNew=($record.Plugin -ceq $new['HerosAdventureCoop.Diagnostics.dll'] -and
    $record.Diagnostics -ceq $new['HerosAdventureCoop.Diagnostics.dll'] -and
    $record.BattlePilot -ceq $new['HerosAdventureCoop.BattlePilot.dll'] -and
    $record.GameUi -ceq $new['HerosAdventureCoop.GameUi.dll'] -and $record.Views -ceq $views)
if($manifestAlreadyNew){
    $differences=@()
    foreach($name in $new.Keys){if($record.CandidateHashes.$name -cne $new[$name]){$differences+="deployment.json CandidateHashes.$name expected=$($new[$name]) actual=$($record.CandidateHashes.$name)"}}
    foreach($role in 'Host','Join'){
        $pluginDir="C:\HeroDual\$role\BepInEx\plugins"
        foreach($name in $new.Keys){
            $actual=Hash (Join-Path $pluginDir $name)
            if($actual -cne $new[$name]){$differences+="$role\$name expected=$($new[$name]) actual=$actual"}
        }
        $actualViews=Hash (Join-Path $pluginDir 'HerosAdventureCoop.Views.dll')
        if($actualViews -cne $views){$differences+="$role\HerosAdventureCoop.Views.dll expected=$views actual=$actualViews"}
    }
    if($differences.Count){throw ('Manifest names the new candidate, but installed files do not all match; no files changed: '+($differences -join '; '))}
    Write-Output 'ALREADY STAGED PASS: deployment.json and both Host/Join plugin folders match the candidate; no files changed.'
    foreach($name in $new.Keys){Write-Output "$name=$($new[$name])"}
    Write-Output "Views=$views"
    return
}
$matched=$null
foreach($b in $baselines){
    if($record.Plugin -ceq $b.Dlls['HerosAdventureCoop.Diagnostics.dll'] -and
       $record.Diagnostics -ceq $b.Dlls['HerosAdventureCoop.Diagnostics.dll'] -and
       $record.BattlePilot -ceq $b.Dlls['HerosAdventureCoop.BattlePilot.dll'] -and
       $record.GameUi -ceq $b.Dlls['HerosAdventureCoop.GameUi.dll'] -and
       $record.Views -ceq $b.Views){
        $matched=$b
        break
    }
}
if($null -eq $matched){
    throw ("deployment.json pre-candidate mismatch (expected v5, v7..v35); no files changed: Plugin=$($record.Plugin) BattlePilot=$($record.BattlePilot) GameUi=$($record.GameUi) Views=$($record.Views)")
}
$old=$matched.Dlls
$oldViews=$matched.Views
foreach($name in $old.Keys){if($record.CandidateHashes.$name -cne $old[$name]){throw "deployment.json CandidateHashes mismatch for $name; expected=$($old[$name]) actual=$($record.CandidateHashes.$name). No files changed."}}
$targets=@()
foreach($role in 'Host','Join'){
    $pluginDir="C:\HeroDual\$role\BepInEx\plugins"
    foreach($name in $dllNames){
        $dest=Join-Path $pluginDir $name
        if((Hash $dest) -cne $old[$name]){throw "Installed DLL differs from expected baseline: $dest"}
        if($new[$name] -cne $old[$name]){$targets+=,[pscustomobject]@{Role=$role;Name=$name;Source=$src[$name];Destination=$dest;Expected=$new[$name]}}
    }
    $installedViews=Join-Path $pluginDir 'HerosAdventureCoop.Views.dll'
        if((Hash $installedViews) -cne $oldViews){throw "Installed Views differs from expected baseline: $installedViews"}
        if($views -cne $oldViews){$targets+=,[pscustomobject]@{Role=$role;Name='HerosAdventureCoop.Views.dll';Source=$viewsFile;Destination=$installedViews;Expected=$views}}
}
$running=@(Get-CimInstance Win32_Process -Filter "Name='Wulin.exe'"|Where-Object{$_.ExecutablePath -like 'C:\HeroDual\*'})
if($running.Count){$running|Select-Object ProcessId,ExecutablePath|Format-Table -AutoSize;throw 'Close both HeroDual game processes normally before staging'}

Write-Output 'PREFLIGHT PASS: expected baseline, candidate hashes, matching Views, and no running test games.'
Write-Output 'Only changed DLLs will be replaced (Diagnostics, BattlePilot, GameUi, Views); targets are hash-checked and backed up.'
if(-not $Commit){Write-Output 'Read-only preflight only. Re-run as Administrator with -Commit to stage.';return}
$principal=[Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if(-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run this script from an elevated Administrator PowerShell'}

$rollback=Join-Path "$candidate/rollback" (([DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ'))+'-'+[guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($rollback)
$records=@()
try{
    foreach($t in $targets){
        $backupDir=Join-Path $rollback $t.Role
        [void][IO.Directory]::CreateDirectory($backupDir)
        $backup=Join-Path $backupDir $t.Name
        Replace-PreservingDacl $t.Source $t.Destination $backup
        $records+=,[pscustomobject]@{Destination=$t.Destination;Backup=$backup}
        if((Hash $t.Destination) -cne $t.Expected){throw "Post-copy hash mismatch: $($t.Destination)"}
    }
    $manifestBackup=Join-Path $rollback 'deployment.json'
    Set-ManifestHashes $record
    $manifestTemp="$manifest.codex-$([guid]::NewGuid().ToString('N')).tmp"
    try{
        [IO.File]::WriteAllText($manifestTemp,($record|ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
        [IO.File]::Replace($manifestTemp,$manifest,$manifestBackup)
    }finally{if([IO.File]::Exists($manifestTemp)){[IO.File]::Delete($manifestTemp)}}
    $records+=,[pscustomobject]@{Destination=$manifest;Backup=$manifestBackup}
    $check=Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json
    if($check.Plugin -cne $new['HerosAdventureCoop.Diagnostics.dll'] -or
       $check.Diagnostics -cne $new['HerosAdventureCoop.Diagnostics.dll'] -or
       $check.BattlePilot -cne $new['HerosAdventureCoop.BattlePilot.dll'] -or
       $check.GameUi -cne $new['HerosAdventureCoop.GameUi.dll'] -or $check.Views -cne $views){throw 'Post-update deployment.json validation failed'}
    foreach($t in $targets){if((Hash $t.Destination) -cne $t.Expected){throw "Final hash mismatch: $($t.Destination)"}}
    Write-Output "STAGED PASS. Rollback copies: $rollback"
    foreach($t in $targets){Write-Output "$($t.Role)\$($t.Name)=$((Hash $t.Destination))"}
    Write-Output "deployment.json Plugin/Diagnostics=$($check.Plugin) BattlePilot=$($check.BattlePilot) GameUi=$($check.GameUi) Views=$($check.Views)"
}catch{
    $failure=$_.Exception.Message
    $rollbackErrors=@()
    foreach($r in @($records)[(@($records).Count-1)..0]){
        if($null -eq $r){continue}
        try{
            $failedBackup="$($r.Backup).failed-$([guid]::NewGuid().ToString('N'))"
            Replace-PreservingDacl $r.Backup $r.Destination $failedBackup
        }catch{$rollbackErrors+="$($r.Destination): $($_.Exception.Message)"}
    }
    if($rollbackErrors.Count){throw "Staging failed: $failure. ROLLBACK FAILED: $($rollbackErrors -join '; ')"}
    throw "Staging failed; all replaced files were rolled back: $failure"
}
